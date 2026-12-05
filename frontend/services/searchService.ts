import apiClient, { API_BASE_URL, getAccessToken } from "./httpClient";
import {
  AskStreamEvent,
  BE_AskAnswerResult,
  BE_SearchPreview,
  BE_SearchResponse,
  SearchTargetType,
} from "./searchTypes";

/**
 * Lấy ảnh đại diện + số like cho các mục kết quả tìm kiếm.
 *
 * SearchService chỉ index nội dung text (chunk) nên kết quả tìm kiếm ngữ nghĩa
 * không có ảnh. Gọi endpoint này để bù ảnh, nhờ đó frontend hiển thị kết quả
 * dạng lưới giống hệt tab tìm kiếm thường.
 *
 * Hỏng thì trả về map rỗng — không được làm hỏng cả kết quả tìm kiếm.
 */
export async function fetchSearchPreviews(
  items: { targetId: string; targetType: SearchTargetType }[],
): Promise<Map<string, BE_SearchPreview>> {
  const previews = new Map<string, BE_SearchPreview>();
  if (items.length === 0) return previews;

  const postIds = items
    .filter((i) => i.targetType === 1)
    .map((i) => i.targetId);
  const reelIds = items
    .filter((i) => i.targetType === 2)
    .map((i) => i.targetId);

  if (postIds.length === 0 && reelIds.length === 0) return previews;

  try {
    const { data } = await apiClient.get<BE_SearchPreview[]>(
      "/post/search-previews",
      {
        params: {
          postIds: postIds.length > 0 ? postIds.join(",") : undefined,
          reelIds: reelIds.length > 0 ? reelIds.join(",") : undefined,
        },
      },
    );
    for (const preview of data || []) {
      previews.set(`${preview.targetType}:${preview.id}`, preview);
    }
  } catch (err) {
    console.warn("[fetchSearchPreviews] failed to hydrate thumbnails:", err);
  }

  return previews;
}

export async function semanticSearch(
  query: string,
  options?: { targetType?: SearchTargetType; limit?: number },
): Promise<BE_SearchResponse> {
  const trimmed = query.trim();
  if (!trimmed) return { items: [], isFallback: false };

  const params: Record<string, string | number> = { query: trimmed };
  if (options?.targetType) params.targetType = options.targetType;
  if (options?.limit) params.limit = options.limit;

  try {
    const { data } = await apiClient.get<BE_SearchResponse>("/search", { params });
    if (!data || !Array.isArray(data.items)) return { items: [], isFallback: false };
    return data;
  } catch (err) {
    console.error("[semanticSearch] API error:", err);
    return { items: [], isFallback: false };
  }
}

/**
 * Gọi /search/ask và báo từng sự kiện SSE theo thứ tự.
 * Hàm resolve khi stream kết thúc.
 */
export async function askUITVibes(
  question: string,
  onEvent: (event: AskStreamEvent) => void,
  signal?: AbortSignal,
): Promise<void> {
  const trimmed = question.trim();
  if (!trimmed) return;

  const token = await getAccessToken();
  const headers: Record<string, string> = {
    "Content-Type": "application/json",
    Accept: "text/event-stream",
  };
  if (token) headers.Authorization = `Bearer ${token}`;

  const response = await fetch(`${API_BASE_URL}/search/ask`, {
    method: "POST",
    headers,
    body: JSON.stringify({ question: trimmed }),
    signal,
  });

  if (!response.ok) {
    const body = await response.text().catch(() => "");
    throw new Error(`Ask request failed with status ${response.status}. ${body}`);
  }

  const reader = response.body?.getReader();
  if (!reader) {
    // Nền tảng không hỗ trợ streaming → đọc hết rồi parse SSE từ text.
    const text = await response.text();
    for (const event of parseSseText(text)) onEvent(event);
    return;
  }

  const decoder = new TextDecoder();
  let buffer = "";

  // eslint-disable-next-line no-constant-condition
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;

    buffer += decoder.decode(value, { stream: true });
    const parts = buffer.split("\n\n");
    buffer = parts.pop() ?? "";

    for (const part of parts) {
      const parsed = parseSseChunk(part);
      if (parsed) onEvent(parsed);
    }
  }

  if (buffer.trim()) {
    const parsed = parseSseChunk(buffer);
    if (parsed) onEvent(parsed);
  }
}

/** Gọi /search/ask không dùng callback — gom kết quả về một object. */
export async function askUITVibesOnce(question: string): Promise<BE_AskAnswerResult> {
  const trimmed = question.trim();
  const empty: BE_AskAnswerResult = {
    answer: "",
    found: false,
    isFallback: false,
    citations: [],
    relatedPosts: [],
  };
  if (!trimmed) return empty;

  let answer = "";
  let found = false;
  let isFallback = false;
  let citations: BE_AskAnswerResult["citations"] = [];
  let relatedPosts: BE_AskAnswerResult["relatedPosts"] = [];

  await askUITVibes(trimmed, (event) => {
    if (event.event === "meta") {
      found = event.data.found;
      isFallback = event.data.isFallback;
      citations = event.data.citations ?? [];
    } else if (event.event === "delta") {
      answer += event.data.text ?? "";
    } else if (event.event === "related") {
      relatedPosts = event.data.posts ?? [];
    }
  });

  return { answer, found, isFallback, citations, relatedPosts };
}

function parseSseText(text: string): AskStreamEvent[] {
  return text
    .split("\n\n")
    .map(parseSseChunk)
    .filter((event): event is AskStreamEvent => event !== null);
}

function parseSseChunk(chunk: string): AskStreamEvent | null {
  let eventName = "message";
  const dataLines: string[] = [];

  for (const line of chunk.split("\n")) {
    if (line.startsWith("event:")) {
      eventName = line.slice(6).trim();
    } else if (line.startsWith("data:")) {
      dataLines.push(line.slice(5).trim());
    }
  }

  if (dataLines.length === 0) return null;

  const raw = dataLines.join("\n");
  try {
    return { event: eventName, data: JSON.parse(raw) } as AskStreamEvent;
  } catch {
    return { event: "delta", data: { text: raw } } as AskStreamEvent;
  }
}

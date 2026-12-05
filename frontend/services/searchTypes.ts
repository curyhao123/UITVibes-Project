export type SearchTargetType = 1 | 2; // 1 = Post, 2 = Reel

export interface BE_SearchResultItem {
  targetId: string;
  targetType: SearchTargetType;
  authorId: string;
  content: string;
  hashtags: string[];
  createdAt: string;
  score: number;
  /**
   * Ảnh đại diện + số like, được frontend hydrate từ PostService
   * (endpoint /post/search-previews) vì index chỉ lưu nội dung text.
   */
  thumbnailUrl?: string | null;
  likesCount?: number;
}

/** Kết quả hydrate ảnh cho một mục tìm kiếm (Post hoặc Reel). */
export interface BE_SearchPreview {
  id: string;
  /** 1 = Post, 2 = Reel (khớp với SearchTargetType). */
  targetType: SearchTargetType;
  thumbnailUrl: string | null;
  likesCount: number;
}

export interface BE_SearchResponse {
  items: BE_SearchResultItem[];
  isFallback: boolean;
}

export interface BE_AskCitation {
  index: number;
  targetId: string;
  targetType: SearchTargetType;
  chunkIndex: number;
  content: string;
  score: number;
}

export interface BE_AskAnswerResult {
  answer: string;
  found: boolean;
  isFallback: boolean;
  citations: BE_AskCitation[];
  relatedPosts: BE_AskCitation[];
}

/** Sự kiện SSE mà /search/ask phát ra. */
export type AskStreamEvent =
  | { event: "meta"; data: { found: boolean; isFallback: boolean; citations: BE_AskCitation[] } }
  | { event: "delta"; data: { text: string } }
  | { event: "related"; data: { posts: BE_AskCitation[] } }
  | { event: "error"; data: { message: string } }
  | { event: "done"; data: Record<string, never> };
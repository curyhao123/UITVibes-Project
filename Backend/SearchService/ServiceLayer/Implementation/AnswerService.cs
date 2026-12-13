using System.Text;
using System.Text.RegularExpressions;
using SearchService.Configurations;
using SearchService.DTOs;
using SearchService.Exceptions;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public partial class AnswerService : IAnswerService
{
    private const string RewriteSystemPrompt = """
        Bạn là bộ viết lại truy vấn tìm kiếm. Nhiệm vụ: chuyển câu hỏi của người dùng
        thành một truy vấn ngắn gọn, đầy đủ ngữ nghĩa, giữ nguyên thuật ngữ chuyên ngành
        và tên riêng (ví dụ "bge-m3", "Hồ Chí Minh"). Bỏ các từ thừa như "cho tôi biết",
        "là gì", "có thể không". Giữ nguyên tiếng Việt. Chỉ trả về duy nhất truy vấn đã viết lại,
        không giải thích, không thêm dấu ngoặc kép.
        """;

    private const string AnswerSystemPrompt = """
        Bạn là trợ lý của UITVibes, trả lời câu hỏi DUY NHẤT trên các đoạn
        trích dẫn được cung cấp. Quy tắc bắt buộc:
        1. Chỉ dùng thông tin trong các đoạn <<<...>>> được cung cấp.
        2. Mỗi câu trả lời phải kèm trích dẫn dạng [n] với n là số thứ tự của đoạn trong danh sách.
        3. Nếu các đoạn không đủ thông tin để trả lời, nói rõ không tìm thấy thông tin trong dữ liệu.
        4. Trả lời bằng tiếng Việt, ngắn gọn, rõ ràng, không bịa thêm thông tin ngoài đoạn trích dẫn.
        5. Không nhắc tới việc bạn được cung cấp "đoạn trích dẫn"; chỉ trích dẫn [n].
        """;

    private static readonly TimeSpan RewriteTimeout = TimeSpan.FromSeconds(20);

    private readonly ISearchService _searchService;
    private readonly ILlmClient _llmClient;
    private readonly IRedisCache _cache;
    private readonly SearchOptions _searchOptions;
    private readonly LlmOptions _llmOptions;
    private readonly ILogger<AnswerService> _logger;

    public AnswerService(
        ISearchService searchService,
        ILlmClient llmClient,
        IRedisCache cache,
        Microsoft.Extensions.Options.IOptions<SearchOptions> searchOptions,
        Microsoft.Extensions.Options.IOptions<LlmOptions> llmOptions,
        ILogger<AnswerService> logger)
    {
        _searchService = searchService;
        _llmClient = llmClient;
        _cache = cache;
        _searchOptions = searchOptions.Value;
        _llmOptions = llmOptions.Value;
        _logger = logger;
    }

    public async Task<AskAnswerResult> AskAsync(Guid userId, string question, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Question must not be empty.", nameof(question));

        var trimmed = question.Trim();
        var cacheKey = BuildCacheKey(userId, trimmed);

        var cached = await _cache.GetStringAsync(cacheKey, ct);
        if (cached is not null)
            return Deserialize(cached);

        var retrieval = await _searchService.RetrieveForAskAsync(userId, trimmed, ct);
        var chunks = retrieval.Chunks;

        if (chunks.Count == 0)
        {
            var empty = AskAnswerResult.NotFound("Không tìm thấy nội dung phù hợp trên UITVibes.");
            await _cache.SetStringAsync(cacheKey, Serialize(empty), TimeSpan.FromMinutes(_llmOptions.CacheMinutes), ct);
            return empty;
        }

        if (!retrieval.IsReranked)
            return AskAnswerResult.Fallback(chunks);

        // Ngưỡng tin cậy: đoạn khớp nhất quá thấp → coi như không có câu trả lời, không gọi LLM.
        var topScore = chunks.Max(c => c.Score);
        if (topScore < _searchOptions.MinRerankScore)
        {
            var lowConfidence = AskAnswerResult.NotFound("Không tìm thấy nội dung phù hợp trên UITVibes.");
            await _cache.SetStringAsync(cacheKey, Serialize(lowConfidence), TimeSpan.FromMinutes(_llmOptions.CacheMinutes), ct);
            return lowConfidence;
        }

        var rewritten = await RewriteQueryAsync(trimmed, ct);
        var context = BuildContext(chunks);
        var userPrompt = BuildUserPrompt(rewritten, context);

        string answer;
        try
        {
            answer = await _llmClient.CompleteAsync(AnswerSystemPrompt, userPrompt, ct);
        }
        catch (LlmServiceException ex)
        {
            _logger.LogWarning(ex, "LLM failed for ask question, falling back to related posts");
            return AskAnswerResult.Fallback(chunks);
        }

        var (cleanAnswer, citations) = VerifyCitations(answer, chunks);

        var result = new AskAnswerResult
        {
            Answer = cleanAnswer,
            Found = true,
            IsFallback = false,
            Citations = citations,
            RelatedPosts = chunks
                .Select((c, i) => new AskCitationDto
                {
                    Index = i + 1,
                    TargetId = c.TargetId,
                    TargetType = c.TargetType,
                    ChunkIndex = c.ChunkIndex,
                    Content = c.Content,
                    Score = c.Score
                })
                .ToList()
        };

        await _cache.SetStringAsync(cacheKey, Serialize(result), TimeSpan.FromMinutes(_llmOptions.CacheMinutes), ct);
        return result;
    }

    private async Task<string> RewriteQueryAsync(string question, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(RewriteTimeout);
            var rewritten = await _llmClient.CompleteAsync(
                RewriteSystemPrompt, question, timeout.Token);
            return string.IsNullOrWhiteSpace(rewritten) ? question : rewritten.Trim();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Query rewrite failed, using the original question");
            return question;
        }
    }

    private static string BuildContext(IReadOnlyList<RankedChunkDto> chunks)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < chunks.Count; i++)
            builder.AppendLine($"[{i + 1}] <<<{chunks[i].Content}>>>");
        return builder.ToString().TrimEnd();
    }

    private static string BuildUserPrompt(string rewrittenQuestion, string context) =>
        $"""
        Câu hỏi: {rewrittenQuestion}

        Các đoạn trích dẫn:
        {context}

        Trả lời câu hỏi dựa trên các đoạn trên và kèm trích dẫn [n].
        """;

    /// <summary>Bỏ các trích dẫn [n] không hợp lệ (ngoài phạm vi đoạn được cấp) và gán targetId.</summary>
    private static (string Answer, List<AskCitationDto> Citations) VerifyCitations(
        string answer, IReadOnlyList<RankedChunkDto> chunks)
    {
        var citations = new List<AskCitationDto>();
        var used = new Dictionary<int, AskCitationDto>();

        foreach (Match match in CitationPattern().Matches(answer))
        {
            if (!int.TryParse(match.Groups[1].Value, out var index)) continue;
            if (index < 1 || index > chunks.Count) continue;

            if (!used.TryGetValue(index, out var citation))
            {
                var chunk = chunks[index - 1];
                citation = new AskCitationDto
                {
                    Index = index,
                    TargetId = chunk.TargetId,
                    TargetType = chunk.TargetType,
                    ChunkIndex = chunk.ChunkIndex,
                    Content = chunk.Content,
                    Score = chunk.Score
                };
                used[index] = citation;
                citations.Add(citation);
            }
        }

        var cleaned = CitationPattern().Replace(answer, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out var index)) return string.Empty;
            return index >= 1 && index <= chunks.Count ? match.Value : string.Empty;
        });

        return (cleaned.Trim(), citations);
    }

    private static string BuildCacheKey(Guid userId, string question)
    {
        var normalized = question.ToLowerInvariant().Trim();
        // SHA256 thay vì string.GetHashCode() — hash của .NET không ổn định giữa các
        // process (randomized hashing) nên cache sẽ không bao giờ trúng.
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(normalized));
        var suffix = Convert.ToHexString(hash)[..16].ToLowerInvariant();
        return $"search:ask:{userId:N}:{suffix}";
    }

    private static string Serialize(AskAnswerResult result) => System.Text.Json.JsonSerializer.Serialize(result);

    private static AskAnswerResult Deserialize(string payload)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<AskAnswerResult>(payload) ?? AskAnswerResult.NotFound();
        }
        catch (System.Text.Json.JsonException)
        {
            return AskAnswerResult.NotFound();
        }
    }

    [GeneratedRegex(@"\[(\d{1,3})\]")]
    private static partial Regex CitationPattern();
}

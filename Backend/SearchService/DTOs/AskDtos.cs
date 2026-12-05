using SearchService.Enums;

namespace SearchService.DTOs;

public class AskRequest
{
    public string Question { get; set; } = string.Empty;
}

public class AskCitationDto
{
    public int Index { get; set; }
    public Guid TargetId { get; set; }
    public ChunkTargetType TargetType { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public double Score { get; set; }
}

public class AskAnswerResult
{
    public string Answer { get; set; } = string.Empty;
    public bool Found { get; set; }
    public bool IsFallback { get; set; }
    public List<AskCitationDto> Citations { get; set; } = [];
    public List<AskCitationDto> RelatedPosts { get; set; } = [];

    public static AskAnswerResult NotFound(string message = "Không tìm thấy nội dung phù hợp trên UITVibes.") => new()
    {
        Answer = message,
        Found = false
    };

    public static AskAnswerResult Fallback(IReadOnlyList<RankedChunkDto> chunks) => new()
    {
        Answer = "Không thể tạo câu trả lời lúc này. Dưới đây là các bài viết liên quan nhất.",
        Found = true,
        IsFallback = true,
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
}

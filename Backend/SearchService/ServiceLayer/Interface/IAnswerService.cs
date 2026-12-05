using SearchService.DTOs;

namespace SearchService.ServiceLayer.Interface;

public interface IAnswerService
{
    /// <summary>Trả lời câu hỏi từ các đoạn đã retrieve; fallback về danh sách bài khi LLM lỗi.</summary>
    Task<AskAnswerResult> AskAsync(Guid userId, string question, CancellationToken ct = default);
}

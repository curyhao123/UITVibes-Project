namespace SearchService.Exceptions;

/// <summary>Lỗi gọi LLM; tầng trên bắt để fallback (vd. trả danh sách bài liên quan).</summary>
public class LlmServiceException : Exception
{
    public LlmServiceException(string message) : base(message) { }

    public LlmServiceException(string message, Exception innerException)
        : base(message, innerException) { }
}

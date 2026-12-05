namespace SearchService.ServiceLayer.Interface;

public interface ILlmClient
{
    /// <summary>Gọi LLM chat completion không streaming; ném LlmServiceException khi lỗi.</summary>
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
}

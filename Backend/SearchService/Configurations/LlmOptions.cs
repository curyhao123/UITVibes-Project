using System.ComponentModel.DataAnnotations;

namespace SearchService.Configurations;

/// <summary>Cấu hình LLM sinh câu trả lời cho /search/ask (DeepSeek).</summary>
public class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>Để trống nếu chưa cấu hình — LLM sẽ báo lỗi và /ask fallback sang danh sách bài.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://api.deepseek.com";

    public string Model { get; set; } = "deepseek-chat";

    [Range(5, 180)]
    public int TimeoutSeconds { get; set; } = 60;

    [Range(256, 8192)]
    public int MaxCompletionTokens { get; set; } = 2048;

    [Range(1, 60)]
    public int CacheMinutes { get; set; } = 10;
}

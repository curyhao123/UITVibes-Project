using System.Text.Json.Serialization;

namespace SearchService.DTOs.Llm;

public class LlmMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}

public class LlmChatRequest
{
    /// <summary>
    /// Tên property phải đặt tường minh: API DeepSeek dùng snake_case
    /// (<c>max_tokens</c>), còn camelCase mặc định của System.Text.Json sẽ gửi
    /// <c>maxTokens</c> và server báo lỗi tham số không hợp lệ.
    /// </summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; }

    [JsonPropertyName("temperature")]
    public double Temperature { get; set; }

    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    [JsonPropertyName("messages")]
    public List<LlmMessage> Messages { get; set; } = [];
}

public class LlmChatChoice
{
    [JsonPropertyName("message")]
    public LlmMessage? Message { get; set; }
}

public class LlmChatResponse
{
    [JsonPropertyName("choices")]
    public List<LlmChatChoice>? Choices { get; set; }
}

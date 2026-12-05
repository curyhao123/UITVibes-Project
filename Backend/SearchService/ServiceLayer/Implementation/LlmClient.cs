using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SearchService.Configurations;
using SearchService.DTOs.Llm;
using SearchService.Exceptions;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public class LlmClient : ILlmClient
{
    public const string HttpClientName = "Llm";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LlmOptions _options;
    private readonly ILogger<LlmClient> _logger;

    public LlmClient(
        IHttpClientFactory httpClientFactory,
        IOptions<LlmOptions> options,
        ILogger<LlmClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<string> CompleteAsync(
        string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new LlmServiceException("Llm:ApiKey is not configured.");

        var request = new LlmChatRequest
        {
            Model = _options.Model,
            MaxTokens = _options.MaxCompletionTokens,
            Temperature = 0.2,
            Stream = false,
            Messages =
            [
                new LlmMessage { Role = "system", Content = systemPrompt },
                new LlmMessage { Role = "user", Content = userPrompt }
            ]
        };

        HttpResponseMessage response;
        try
        {
            // DeepSeek yêu cầu "Authorization: Bearer {apiKey}". Thiếu header này thì
            // server trả 401 và /ask luôn rơi về fallback danh sách bài liên quan.
            // Gắn trực tiếp vào request (không phụ thuộc cấu hình của named HttpClient)
            // để hành vi không đổi khi client được tạo bởi factory khác.
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
            {
                Content = JsonContent.Create(request, options: null)
            };
            httpRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);

            response = await client.SendAsync(httpRequest, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "LLM request failed");
            throw new LlmServiceException("LLM server is unreachable or timed out.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning("LLM returned {Status}: {Body}", (int)response.StatusCode, body);
                throw new LlmServiceException($"LLM server returned HTTP {(int)response.StatusCode}.");
            }

            LlmChatResponse? chat;
            try
            {
                chat = await response.Content.ReadFromJsonAsync<LlmChatResponse>(
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);
            }
            catch (JsonException ex)
            {
                throw new LlmServiceException("LLM server returned invalid JSON.", ex);
            }

            var content = chat?.Choices?.FirstOrDefault()?.Message?.Content;
            if (string.IsNullOrWhiteSpace(content))
                throw new LlmServiceException("LLM server returned an empty answer.");

            return content;
        }
    }
}

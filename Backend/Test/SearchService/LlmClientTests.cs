using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SearchService.Configurations;
using SearchService.Exceptions;
using SearchService.ServiceLayer.Implementation;

namespace Test.SearchService;

public class LlmClientTests
{
    private const string ApiKey = "sk-test-key";

    private static (LlmClient Client, RecordingHandler Handler) Create(string apiKey = ApiKey)
    {
        var handler = new RecordingHandler();
        var client = new LlmClient(
            new FakeHttpClientFactory(handler),
            Options.Create(new LlmOptions { ApiKey = apiKey }),
            NullLogger<LlmClient>.Instance);
        return (client, handler);
    }

    [Fact]
    public async Task CompleteAsync_SendsAuthorizationBearerHeader()
    {
        var (client, handler) = Create();

        await client.CompleteAsync("system", "user");

        Assert.NotNull(handler.Authorization);
        Assert.StartsWith("Bearer ", handler.Authorization);
        Assert.Contains(ApiKey, handler.Authorization);
    }

    [Fact]
    public async Task CompleteAsync_ReturnsContent()
    {
        var (client, _) = Create();

        var answer = await client.CompleteAsync("system", "user");

        Assert.Equal("Lịch thi bắt đầu ngày 15/12.", answer);
    }

    [Fact]
    public async Task CompleteAsync_MissingApiKey_ThrowsLlmServiceException()
    {
        var (client, _) = Create(string.Empty);

        await Assert.ThrowsAsync<LlmServiceException>(() => client.CompleteAsync("system", "user"));
    }

    [Fact]
    public async Task CompleteAsync_ServerError_ThrowsLlmServiceException()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized);
        var client = new LlmClient(
            new FakeHttpClientFactory(handler),
            Options.Create(new LlmOptions { ApiKey = ApiKey }),
            NullLogger<LlmClient>.Instance);

        await Assert.ThrowsAsync<LlmServiceException>(() => client.CompleteAsync("system", "user"));
    }

    [Fact]
    public async Task CompleteAsync_InvalidJson_ThrowsLlmServiceException()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{ not json");
        var client = new LlmClient(
            new FakeHttpClientFactory(handler),
            Options.Create(new LlmOptions { ApiKey = ApiKey }),
            NullLogger<LlmClient>.Instance);

        await Assert.ThrowsAsync<LlmServiceException>(() => client.CompleteAsync("system", "user"));
    }

    [Fact]
    public async Task CompleteAsync_EmptyAnswer_ThrowsLlmServiceException()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """{"choices":[{"message":{"content":"  "}}]}""");
        var client = new LlmClient(
            new FakeHttpClientFactory(handler),
            Options.Create(new LlmOptions { ApiKey = ApiKey }),
            NullLogger<LlmClient>.Instance);

        await Assert.ThrowsAsync<LlmServiceException>(() => client.CompleteAsync("system", "user"));
    }

    [Fact]
    public async Task CompleteAsync_PostsToChatCompletionsWithModel()
    {
        var (client, handler) = Create();

        await client.CompleteAsync("system", "user");

        Assert.Equal("/chat/completions", handler.Path);
        Assert.Contains("\"model\"", handler.Body);
        Assert.Contains("\"messages\"", handler.Body);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string? _overrideBody;

        public RecordingHandler(HttpStatusCode status = HttpStatusCode.OK, string? overrideBody = null)
        {
            _status = status;
            _overrideBody = overrideBody;
        }

        public string? Authorization { get; private set; }
        public string Path { get; private set; } = string.Empty;
        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Authorization = request.Headers.Authorization?.ToString();
            Path = request.RequestUri!.AbsolutePath;
            Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);

            var json = _overrideBody
                ?? """{"choices":[{"message":{"role":"assistant","content":"Lịch thi bắt đầu ngày 15/12."}}]}""";

            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
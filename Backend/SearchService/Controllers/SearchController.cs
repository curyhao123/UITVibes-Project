using System.Text;
using Microsoft.AspNetCore.Mvc;
using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace SearchService.Controllers;

[ApiController]
[Route("api/search")]
public class SearchController : ControllerBase
{
    private const int StreamChunkSize = 60;

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions =
        new(System.Text.Json.JsonSerializerDefaults.Web)
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

    private readonly ISearchService _searchService;
    private readonly IAnswerService _answerService;
    private readonly ILogger<SearchController> _logger;

    public SearchController(
        ISearchService searchService,
        IAnswerService answerService,
        ILogger<SearchController> logger)
    {
        _searchService = searchService;
        _answerService = answerService;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] SearchRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new { message = "Missing or invalid X-User-Id header." });

        try
        {
            var response = await _searchService.SearchAsync(userId, request, ct);
            return Ok(response);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Search failed for query {Query}", request.Query);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Search failed." });
        }
    }

    [HttpPost("ask")]
    public async Task Ask([FromBody] AskRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            await WriteEventAsync("error", new { message = "Missing or invalid X-User-Id header." }, ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.Question))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteEventAsync("error", new { message = "Question must not be empty." }, ct);
            return;
        }

        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        AskAnswerResult result;
        try
        {
            result = await _answerService.AskAsync(userId, request.Question, ct);
        }
        catch (ArgumentException ex)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteEventAsync("error", new { message = ex.Message }, ct);
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ask failed for question");
            Response.StatusCode = StatusCodes.Status500InternalServerError;
            await WriteEventAsync("error", new { message = "Ask failed." }, ct);
            return;
        }

        await WriteEventAsync("meta", new
        {
            found = result.Found,
            isFallback = result.IsFallback,
            citations = result.Citations
        }, ct);

        foreach (var chunk in SplitIntoChunks(result.Answer))
            await WriteEventAsync("delta", new { text = chunk }, ct);

        if (result.RelatedPosts.Count > 0)
            await WriteEventAsync("related", new { posts = result.RelatedPosts }, ct);

        await WriteEventAsync("done", new { }, ct);
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Gateway chỉ forward <c>X-User-Id</c> sau khi xác thực JWT và đã xoá bản do
    /// client tự gửi, nên header này đáng tin. Thiếu header → coi như chưa đăng nhập.
    /// </summary>
    private bool TryGetUserId(out Guid userId)
    {
        var header = Request.Headers["X-User-Id"].FirstOrDefault();
        var parsed = Guid.TryParse(header, out var value) && value != Guid.Empty;
        userId = parsed ? value : Guid.Empty;
        return parsed;
    }

    private static IEnumerable<string> SplitIntoChunks(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;

        var index = 0;
        while (index < text.Length)
        {
            var length = Math.Min(StreamChunkSize, text.Length - index);
            yield return text.Substring(index, length);
            index += length;
        }
    }

    private async Task WriteEventAsync<T>(string eventName, T payload, CancellationToken ct)
    {
        // UnsafeRelaxedJsonEscaping: mặc định System.Text.Json escape mọi ký tự
        // non-ASCII thành \uXXXX → tiếng Việt bị đọc lại thành "Lịch" dạng
        // "L\u1ECBch" trong payload SSE, khó đọc khi debug và tốn băng thông.
        var json = System.Text.Json.JsonSerializer.Serialize(payload, JsonOptions);
        var builder = new StringBuilder();
        builder.Append("event: ").Append(eventName).Append('\n');
        builder.Append("data: ").Append(json).Append("\n\n");

        await Response.WriteAsync(builder.ToString(), ct);
        await Response.Body.FlushAsync(ct);
    }
}

using Microsoft.AspNetCore.Mvc;
using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace SearchService.Controllers;

[ApiController]
[Route("api/search/admin")]
public class SearchAdminController : ControllerBase
{
    private readonly IReindexJob _reindexJob;
    private readonly IAdminIdentityResolver _adminIdentityResolver;
    private readonly ISearchEvalRunner _evalRunner;

    public SearchAdminController(
        IReindexJob reindexJob,
        IAdminIdentityResolver adminIdentityResolver,
        ISearchEvalRunner evalRunner)
    {
        _reindexJob = reindexJob;
        _adminIdentityResolver = adminIdentityResolver;
        _evalRunner = evalRunner;
    }

    [HttpPost("reindex")]
    public IActionResult StartReindex()
    {
        var denied = CheckAdmin();
        if (denied != null) return denied;

        if (!_reindexJob.TryStart())
            return Conflict(new { message = "A reindex job is already running.", status = _reindexJob.GetStatus() });

        return Accepted(new { message = "Reindex started.", status = _reindexJob.GetStatus() });
    }

    [HttpGet("reindex")]
    public IActionResult GetReindexStatus()
    {
        var denied = CheckAdmin();
        if (denied != null) return denied;

        return Ok(_reindexJob.GetStatus());
    }

    /// <summary>
    /// Chạy bộ đánh giá (mục 5.3) và trả về Recall@5/10, MRR, độ trễ p50/p95/p99.
    ///
    /// Vài tham số:
    /// <list type="bullet">
    /// <item><c>viewerId</c> — dùng làm người xem để lọc quyền xem theo đúng ngữ cảnh thật.</item>
    /// <item><c>limit</c> — số kết quả lấy để chấm (mặc định 10).</item>
    /// <item><c>useSeedQueries</c> — dùng bộ truy vấn mẫu đi kèm (mặc định true).</item>
    /// </list>
    ///
    /// Chỉ câu nào đã gán nhãn <c>ExpectedTargetIds</c> mới được tính vào Recall;
    /// các câu còn lại vẫn chạy để đo độ trễ nhưng bị loại khỏi mẫu số.
    /// </summary>
    [HttpPost("evaluate")]
    public async Task<IActionResult> Evaluate(
        [FromBody] SearchEvalRequest? request,
        CancellationToken ct)
    {
        var denied = CheckAdmin();
        if (denied != null) return denied;

        request ??= new SearchEvalRequest();

        var queries = request.Queries is { Count: > 0 }
            ? request.Queries
            : SearchEvalSeedQueries.All.ToList();

        if (queries.Count == 0)
            return BadRequest(new { message = "No evaluation queries supplied." });

        var report = await _evalRunner.RunAsync(queries, request.ViewerId, request.Limit, ct);

        return Ok(report);
    }

    private IActionResult? CheckAdmin()
    {
        // JWT được verify tại chỗ (fallback header gateway khi chưa cấu hình Jwt:Key).
        if (_adminIdentityResolver.GetAdminId(HttpContext) is null)
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Admin role required." });

        return null;
    }
}

public class SearchEvalRequest
{
    /// <summary>Người xem dùng để áp dụng lọc quyền xem (Public/Followers/block).</summary>
    public Guid ViewerId { get; set; }

    /// <summary>Số kết quả lấy để chấm. Mặc định 10 (khớp SearchTopK).</summary>
    public int Limit { get; set; } = 10;

    /// <summary>Bộ truy vấn tuỳ chỉnh. Rỗng → dùng <see cref="SearchEvalSeedQueries.All"/>.</summary>
    public List<SearchEvalQuery>? Queries { get; set; }
}

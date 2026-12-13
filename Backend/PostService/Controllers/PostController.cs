using Microsoft.AspNetCore.Mvc;
using PostService.DTOs;
using PostService.Enums;
using PostService.Models;
using PostService.ServiceLayer.Interface;
using RabbitMQ.Client;

namespace PostService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PostController : ControllerBase
{
    private readonly IPostService _postService;
    private readonly IRepostService _repostService;
    private readonly IBookmarkService _bookmarkService;
    private readonly IPostViewService _postViewService;
    private readonly ILogger<PostController> _logger;

    public PostController(IPostService postService, ILogger<PostController> logger,
        IBookmarkService bookmarkService, IRepostService repostService, IPostViewService postViewService)
    {
        _postService = postService;
        _logger = logger;
        _bookmarkService = bookmarkService;
        _repostService = repostService;
        _postViewService = postViewService;
    }

    /// Create a new post
    [HttpPost]
    public async Task<ActionResult<PostDto>> CreatePost([FromBody] CreatePostRequest request)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            var post = await _postService.CreatePostAsync(userId, request);
            return CreatedAtAction(nameof(GetPost), new { id = post.Id }, post);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating post for user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while creating post" });
        }
    }

    /// Get post by ID
    [HttpGet("{id}")]
    public async Task<ActionResult<PostDto>> GetPost(Guid id)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        Guid? currentUserId = null;
        if (!string.IsNullOrEmpty(userIdHeader) && Guid.TryParse(userIdHeader, out var userId))
        {
            currentUserId = userId;
        }

        try
        {
            var post = await _postService.GetPostByIdAsync(id, currentUserId);
            return Ok(post);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Post not found" });
        }
    }


    /// Get posts by user
    [HttpGet("user/{userId}")]
    public async Task<ActionResult<List<PostDto>>> GetUserPosts(
        Guid userId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        if (take > 50) take = 50;

        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        Guid? currentUserId = null;
        if (!string.IsNullOrEmpty(userIdHeader) && Guid.TryParse(userIdHeader, out var parsedUserId))
        {
            currentUserId = parsedUserId;
        }

        var posts = await _postService.GetUserPostsAsync(userId, currentUserId, skip, take);
        return Ok(posts);
    }

    /// Get posts for the currently authenticated user (uses JWT X-User-Id, no URL param needed)
    [HttpGet("my-posts")]
    public async Task<ActionResult<List<PostDto>>> GetMyPosts(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        if (take > 50) take = 50;

        var posts = await _postService.GetUserPostsAsync(userId, userId, skip, take);
        return Ok(posts);
    }

    /// Ranked discovery feed: approved posts from everyone except the viewer and blocked users
    [HttpGet("for-you")]
    public async Task<ActionResult<List<PostDto>>> GetForYouFeed(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20,
        [FromQuery] DateTime? asOf = null)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        if (skip < 0) skip = 0;
        if (take < 1) take = 20;
        if (take > 50) take = 50;

        var posts = await _postService.GetForYouFeedAsync(userId, skip, take, asOf);
        return Ok(posts);
    }

    /// Record how long the viewer kept feed posts on screen; feeds the For You interest profile
    [HttpPost("views")]
    public async Task<IActionResult> RecordViews([FromBody] RecordPostViewsRequest request)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            await _postViewService.RecordViewsAsync(userId, request.Views);
            return NoContent();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recording post views for user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while recording post views" });
        }
    }

    /// Get feed for current user
    [HttpGet("feed")]
    public async Task<ActionResult<List<PostDto>>> GetFeed(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        if (take > 50) take = 50;

        var posts = await _postService.GetFeedAsync(userId, skip, take);
        return Ok(posts);
    }

    /// <summary>
    /// Lấy ảnh đại diện + số like cho danh sách id (Post và Reel).
    ///
    /// SearchService chỉ lưu nội dung text trong index nên kết quả tìm kiếm ngữ nghĩa
    /// không có ảnh. Endpoint này cho frontend lấy ảnh để hiển thị kết quả dạng lưới
    /// đồng bộ với tìm kiếm thường.
    /// </summary>
    [HttpGet("search-previews")]
    public async Task<ActionResult<List<PostSearchPreviewDto>>> GetSearchPreviews(
        [FromQuery] string? postIds,
        [FromQuery] string? reelIds)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        Guid? currentUserId = null;
        if (!string.IsNullOrEmpty(userIdHeader) && Guid.TryParse(userIdHeader, out var uid))
            currentUserId = uid;

        var parsedPostIds = ParseIds(postIds);
        var parsedReelIds = ParseIds(reelIds);

        if (parsedPostIds.Count == 0 && parsedReelIds.Count == 0)
            return Ok(new List<PostSearchPreviewDto>());

        var previews = await _postService.GetSearchPreviewsAsync(parsedPostIds, parsedReelIds, currentUserId);
        return Ok(previews);
    }

    /// <summary>Parse danh sách id phân tách bằng dấu phẩy, bỏ qua id không hợp lệ.</summary>
    private static List<Guid> ParseIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];

        var ids = new List<Guid>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var id) && id != Guid.Empty)
                ids.Add(id);
        }
        return ids;
    }

    /// Update post
    [HttpPut("{id}")]
    public async Task<ActionResult<PostDto>> UpdatePost(Guid id, [FromBody] UpdatePostRequest request)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            var post = await _postService.UpdatePostAsync(id, userId, request);
            return Ok(post);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Post not found" });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Forbid(ex.Message);
        }
    }


    /// Delete post
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeletePost(Guid id)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            await _postService.DeletePostAsync(id, userId);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Post not found" });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Forbid(ex.Message);
        }
    }

    /// Upload media for post
    [HttpPost("media")]
    [RequestSizeLimit(10 * 1024 * 1024)] // 10MB for images
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<MediaUploadResponse>> UploadMedia([FromForm] UploadMediaRequest request)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        if (request.File == null || request.File.Length == 0)
        {
            return BadRequest(new { message = "No file provided" });
        }

        try
        {
            var result = await _postService.UploadMediaAsync(request.File);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error uploading media for user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while uploading media" });
        }
    }

    [HttpPost("{postId}/like")]
    public async Task<ActionResult<LikeResponse>> LikePost(Guid postId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            var response = await _postService.LikePostAsync(postId, userId);
            return Ok(response);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error liking post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while liking post" });
        }
    }

    [HttpDelete("{postId}/like")]
    public async Task<IActionResult> UnlikePost(Guid postId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            await _postService.UnlikePostAsync(postId, userId);
            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error unliking post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while unliking post" });
        }
    }

    [HttpGet("{postId}/likes")]
    public async Task<ActionResult<List<LikeDto>>> GetPostLikes(
        Guid postId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (take > 100) take = 100;

        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        Guid? currentUserId = null;
        if (!string.IsNullOrEmpty(userIdHeader) && Guid.TryParse(userIdHeader, out var userId))
        {
            currentUserId = userId;
        }

        try
        {
            var likes = await _postService.GetPostLikesAsync(postId, currentUserId, skip, take);
            return Ok(likes);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }
    [HttpPost("{postId}/bookmark")]
    public async Task<ActionResult<BookmarkDto>> BookmarkPost(Guid postId, [FromBody] string? collection = null)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            CreateBookmarkRequest request = new CreateBookmarkRequest();
            request.PostId = postId;
            request.UserId = userId;
            if (collection != null)
                request.Collection = collection;
            var bookmark = await _bookmarkService.CreateBookmarkAsync(request);
            return Ok(bookmark);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error bookmarking post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while bookmarking post" });
        }
    }

    [HttpDelete("{postId}/bookmark")]
    public async Task<IActionResult> RemoveBookmark(Guid postId) // ✅ Correct parameter
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();

        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            await _bookmarkService.DeleteBookmarkAsync(postId, userId);
            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error removing bookmark for post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while removing bookmark" });
        }
    }

    [HttpGet("bookmarks")]
    public async Task<ActionResult<List<BookmarkDto>>> GetUserBookmarks(
        [FromQuery] string? collection = null,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            var bookmarks = await _bookmarkService.GetBookmarksByUserAsync(userId, collection, skip, take);
            return Ok(bookmarks);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving bookmarks for user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while retrieving bookmarks" });
        }
    }

    // GET /api/posts/users/{userId}/reposts?skip=0&take=20

    [HttpGet("{userId}/reposts")]
    public async Task<IActionResult> GetUserReposts(
        Guid userId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var CurrentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            take = Math.Clamp(take, 1, 50);

            var reposts = await _repostService.GetUserRepostsAsync(userId, CurrentUserId, skip, take);
            return Ok(reposts);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting reposts for user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred" });
        }
    }

    // POST /api/posts/{postId}/repost

    [HttpPost("{postId}/repost")]
    public async Task<IActionResult> CreateRepost(Guid postId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            var response = await _repostService.CreateRepostAsync(postId, userId);
            return Ok(response);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating repost for post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while creating repost" });
        }
    }

    // DELETE /api/posts/{postId}/repost
    [HttpDelete("{postId}/repost")]
    public async Task<IActionResult> UndoRepost(Guid postId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            await _repostService.UndoRepostAsync(postId, userId);
            return Ok(new { message = "Repost undone successfully" });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error undoing repost for post {PostId} by user {UserId}", postId, userId);
            return StatusCode(500, new { message = "An error occurred while undoing repost" });
        }
    }

    // GET /api/posts/{postId}/repost/status
    [HttpGet("{postId:guid}/repost/status")]
    public async Task<IActionResult> GetRepostStatus(Guid postId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var CurrentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            var hasReposted = await _repostService.HasRepostedAsync(postId, CurrentUserId);
            return Ok(new { postId, hasReposted });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting repost status for post {PostId}", postId);
            return StatusCode(500, new { message = "An error occurred" });
        }
    }

    [HttpGet("post-report")]
    public async Task<ActionResult<List<PostReportDto>>> GetPostReports(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20,
        [FromQuery] ReportStatus? status = null)
    {
        var userRoleHeader = Request.Headers["X-User-Role"].FirstOrDefault();
        if (string.IsNullOrEmpty(userRoleHeader) || userRoleHeader != "Admin")
        {
            return StatusCode(403, new { message = "Admin role required to access this endpoint" });
        }
        try
        {
            var reports = await _postService.GetPostReportsAsync(skip, take, status);
            return Ok(reports);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving post reports)");
            return StatusCode(500, new { message = "An error occurred while retrieving post reports" });
        }
    }

    [HttpPost("post-report")]
    public async Task<ActionResult<PostReportDto>> CreatePostReport([FromBody] ReportPostRequest request)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            var report = await _postService.CreatePostReportAsync(userId, request);
            return Ok(report);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating post report for post {PostId} by user {UserId}", request.PostId, userId);
            return StatusCode(500, new { message = "An error occurred while creating post report" });
        }

    }

    [HttpPatch("post-report/{reportId}/resolve")]
    public async Task<ActionResult<PostReportDto>> ResolvePostReport(Guid reportId, [FromBody] ResolvePostReportRequest? request = null)
    {
        var userRoleHeader = Request.Headers["X-User-Role"].FirstOrDefault();
        if (string.IsNullOrEmpty(userRoleHeader) || userRoleHeader != "Admin")
        {
            return StatusCode(403, new { message = "Admin role required to access this endpoint" });
        }
        try
        {
            var report = await _postService.ResolvePostReportAsync(reportId, request?.AdminNote);
            return Ok(report);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Report not found" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error resolving post report {ReportId}", reportId);
            return StatusCode(500, new { message = "An error occurred while resolving report" });
        }
    }

    [HttpPatch("post-report/{reportId}/reject")]
    public async Task<ActionResult<PostReportDto>> DismissPostReport(Guid reportId, [FromBody] ResolvePostReportRequest? request = null)
    {
        var userRoleHeader = Request.Headers["X-User-Role"].FirstOrDefault();
        if (string.IsNullOrEmpty(userRoleHeader) || userRoleHeader != "Admin")
        {
            return StatusCode(403, new { message = "Admin role required to access this endpoint" });
        }
        try
        {
            var report = await _postService.DismissPostReportAsync(reportId, request?.AdminNote);
            return Ok(report);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Report not found" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error dismissing post report {ReportId}", reportId);
            return StatusCode(500, new { message = "An error occurred while dismissing report" });
        }
    }

    [HttpPost("{postId}/visibility")]
    public async Task<ActionResult<PostDto>> ChangePostVisibility(Guid postId, [FromBody] PostVisibility postVisibility)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var userId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        try
        {
            var post = await _postService.ChangePostVisibilityAsync(postId, userId, postVisibility);
            return Ok(post);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Post not found" });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Forbid(ex.Message);
        }
    }
}
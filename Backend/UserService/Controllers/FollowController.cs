using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using UserService.DTOs;
using UserService.ServiceLayer.Interface;

namespace UserService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FollowController : ControllerBase
{
    private readonly IFollowService _followService;
    private readonly ILogger<FollowController> _logger;

    public FollowController(IFollowService followService, ILogger<FollowController> logger)
    {
        _followService = followService;
        _logger = logger;
    }

    //[Authorize]
    [HttpPost("{userId}")]
    public async Task<ActionResult<FollowDto>> FollowUser(Guid userId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var currentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            var follow = await _followService.FollowUserAsync(currentUserId, userId);
            return Ok(follow);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error following user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while following user" });
        }
    }


    //[Authorize]
    [HttpDelete("{userId}")]
    public async Task<IActionResult> UnfollowUser(Guid userId)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var currentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            await _followService.UnfollowUserAsync(currentUserId, userId);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error unfollowing user {UserId}", userId);
            return StatusCode(500, new { message = "An error occurred while unfollowing user" });
        }
    }


    //[Authorize]
    [HttpGet("{userId}/is-following")]
    public async Task<ActionResult<bool>> IsFollowing(Guid userId, [FromQuery] Guid? currentUserId = null)
    {
        if (!currentUserId.HasValue)
        {
            return Ok(new { isFollowing = false });
        }
        var isFollowing = await _followService.IsFollowingAsync(currentUserId.Value, userId);
        return Ok(new { isFollowing });
    }


    [HttpGet("{userId}/stats")]
    public async Task<ActionResult<UserFollowStatsDto>> GetFollowStats(Guid userId, [FromQuery] Guid? currentUserId = null)
    {
        try
        {
            var stats = await _followService.GetFollowStatsAsync(userId, currentUserId);
            return Ok(stats);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [HttpGet("{userId}/followers")]
    public async Task<ActionResult<List<FollowerListDto>>> GetFollowers(
        Guid userId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (take > 100) take = 100; // Limit max results

        var followers = await _followService.GetFollowersAsync(userId, skip, take);
        return Ok(followers);
    }


    [HttpGet("{userId}/following")]
    public async Task<ActionResult<List<FollowerListDto>>> GetFollowing(
        Guid userId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (take > 100) take = 100; // Limit max results

        var following = await _followService.GetFollowingAsync(userId, skip, take);
        return Ok(following);
    }

    [HttpGet("me/followers")]
    public async Task<ActionResult<List<FollowerListDto>>> GetMyFollowers(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (take > 100) take = 100; // Limit max results

        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var currentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        var followers = await _followService.GetFollowersAsync(currentUserId, skip, take);
        return Ok(followers);
    }

    [HttpGet("me/following")]
    public async Task<ActionResult<List<FollowerListDto>>> GetMyFollowing(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50)
    {
        if (take > 100) take = 100; // Limit max results

        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var currentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }
        var following = await _followService.GetFollowingAsync(currentUserId, skip, take);
        return Ok(following);
    }

    [HttpGet("{userId}/friends")]
    public async Task<ActionResult<List<FriendListOnlineDto>>> GetFriends(
        Guid userId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20)
    {
        if (take > 20) take = 20; // Limit max results

        var friends = await _followService.GetFriendListsAsync(userId, skip, take);
        return Ok(friends);
    }

    /// <summary>
    /// Danh sách người nên theo dõi cho màn hình search / onboarding.
    /// Xếp theo bạn chung, rồi sở thích (hashtag + tương tác) lấy từ PostService, rồi độ phổ biến.
    /// </summary>
    /// <remarks>
    /// GET /api/follow/suggested?limit=6
    /// Auth: required (caller is taken from the X-User-Id header set by the gateway).
    /// </remarks>
    [HttpGet("suggested")]
    public async Task<ActionResult<List<SuggestedUserDto>>> GetSuggestedUsers(
        [FromQuery] int limit = 6)
    {
        var userIdHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrEmpty(userIdHeader) || !Guid.TryParse(userIdHeader, out var currentUserId))
        {
            return Unauthorized(new { message = "User ID not found in request headers" });
        }

        try
        {
            var suggestions = await _followService.GetSuggestedUsersAsync(currentUserId, limit);
            return Ok(suggestions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting suggested users for {UserId}", currentUserId);
            return StatusCode(500, new { message = "An error occurred while fetching suggested users" });
        }
    }
}
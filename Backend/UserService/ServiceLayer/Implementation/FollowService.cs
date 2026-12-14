using Microsoft.EntityFrameworkCore;
using UserService.DTOs;
using UserService.Messaging.Interface;
using UserService.Models;
using UserService.ServiceLayer.Interface;

namespace UserService.ServiceLayer.Implementation;

public class FollowService : IFollowService
{
    // Chỉ chấm điểm tối đa ngần này ứng viên để không kéo cả bảng hồ sơ về mỗi lần mở search.
    private const int SuggestionCandidateLimit = 500;
    private const double MutualWeight = 1.0;
    private const double AffinityWeight = 0.6;
    private const double PopularityWeight = 0.25;

    private readonly UserDbContext _context;
    private readonly ILogger<FollowService> _logger;
    private readonly IUserFollowPublisher _userFollowPublisher;
    private readonly IPostCountRpcClient _postCountRpcClient;
    private readonly IUserAffinityRpcClient _userAffinityRpcClient;

    public FollowService(
        UserDbContext context,
        ILogger<FollowService> logger,
        IUserFollowPublisher userFollowPublisher,
        IPostCountRpcClient postCountRpcClient,
        IUserAffinityRpcClient userAffinityRpcClient)
    {
        _context = context;
        _logger = logger;
        _userFollowPublisher = userFollowPublisher;
        _postCountRpcClient = postCountRpcClient;
        _userAffinityRpcClient = userAffinityRpcClient;
    }

    public async Task<FollowDto> FollowUserAsync(Guid followerId, Guid followingId)
    {
        // Validate: Cannot follow yourself
        if (followerId == followingId)
        {
            throw new InvalidOperationException("Cannot follow yourself");
        }

        var blocked = await _context.Blocks
            .AnyAsync(b => (b.BlockerId == followerId && b.BlockedId == followingId) ||
                           (b.BlockerId == followingId && b.BlockedId == followerId));
        if (blocked)
        {
            throw new InvalidOperationException("Cannot follow user due to block relationship");
        }

        var followerProfile = await _context.UserProfiles
           .FirstOrDefaultAsync(p => p.UserId == followerId);
        var followingProfile = await _context.UserProfiles
            .FirstOrDefaultAsync(p => p.UserId == followingId);

        if (followerProfile == null)
        {
            throw new KeyNotFoundException($"Follower user not found: {followerId}");
        }

        if (followingProfile == null)
        {
            throw new KeyNotFoundException($"Following user not found: {followingId}");
        }

        // Check if already following
        var existingFollow = await _context.Follows
            .FirstOrDefaultAsync(f => f.FollowerId == followerId && f.FollowingId == followingId);

        if (existingFollow != null)
        {
            throw new InvalidOperationException("Already following this user");
        }

        // Create follow relationship
        var follow = new Follow
        {
            Id = Guid.NewGuid(),
            FollowerId = followerId,
            FollowingId = followingId,
            CreatedAt = DateTime.UtcNow
        };

        _context.Follows.Add(follow);

        followerProfile.FollowingCount++;
        followingProfile.FollowersCount++;
        followerProfile.UpdatedAt = DateTime.UtcNow;
        followingProfile.UpdatedAt = DateTime.UtcNow;


        await _context.SaveChangesAsync();

        _logger.LogInformation("User {FollowerId} followed user {FollowingId}", followerId, followingId);

        var followerName = followerProfile.DisplayName ?? "Someone";
        var followAt = follow.CreatedAt;

        try
        {
            await _userFollowPublisher.PublishAsync(new UserFollowedEvent(
                followerId,
                followingId,
                followerName,
                followAt));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish UserFollowed event for follower {FollowerId} and followee {FolloweeId}", followerId, followingId);
        }

        return new FollowDto
        {
            Id = follow.Id,
            FollowerId = follow.FollowerId,
            FollowingId = follow.FollowingId,
            CreatedAt = follow.CreatedAt
        };
    }

    public async Task UnfollowUserAsync(Guid followerId, Guid followingId)
    {
        // Validate: Cannot unfollow yourself
        if (followerId == followingId)
        {
            throw new InvalidOperationException("Invalid operation");
        }

        // Find follow relationship
        var follow = await _context.Follows
            .FirstOrDefaultAsync(f => f.FollowerId == followerId && f.FollowingId == followingId);

        if (follow == null)
        {
            throw new KeyNotFoundException("Follow relationship not found");
        }

        // Remove follow relationship
        _context.Follows.Remove(follow);

        // Update follower/following counts
        var followerProfile = await _context.UserProfiles.FirstOrDefaultAsync(p => p.UserId == followerId);
        var followingProfile = await _context.UserProfiles.FirstOrDefaultAsync(p => p.UserId == followingId);

        if (followerProfile != null && followerProfile.FollowingCount > 0)
        {
            followerProfile.FollowingCount--;
        }

        if (followingProfile != null && followingProfile.FollowersCount > 0)
        {
            followingProfile.FollowersCount--;
        }

        await _context.SaveChangesAsync();

        _logger.LogInformation("User {FollowerId} unfollowed user {FollowingId}", followerId, followingId);
    }

    public async Task<bool> IsFollowingAsync(Guid followerId, Guid followingId)
    {
        return await _context.Follows
            .AnyAsync(f => f.FollowerId == followerId && f.FollowingId == followingId);
    }

    public async Task<UserFollowStatsDto> GetFollowStatsAsync(Guid userId, Guid? currentUserId = null)
    {
        var profile = await _context.UserProfiles
            .FirstOrDefaultAsync(p => p.UserId == userId);

        if (profile == null)
        {
            // A profile that has not been provisioned yet still has well-defined
            // (all-zero) stats. Returning them keeps the client boot sequence working
            // instead of failing the whole login on a 404.
            _logger.LogWarning(
                "No UserProfile for user {UserId}; returning zeroed follow stats", userId);

            var emptyStats = new UserFollowStatsDto
            {
                UserId = userId,
                PostsCount = await GetPostsCountAsync(userId),
                IsFollowing = false,
                IsFollowedBy = false
            };

            if (currentUserId.HasValue && currentUserId.Value != userId)
            {
                emptyStats.IsFollowing = await IsFollowingAsync(currentUserId.Value, userId);
                emptyStats.IsFollowedBy = await IsFollowingAsync(userId, currentUserId.Value);
            }

            return emptyStats;
        }

        var stats = new UserFollowStatsDto
        {
            UserId = userId,
            DisplayName = profile.DisplayName,
            AvatarUrl = profile.AvatarUrl,
            FollowersCount = profile.FollowersCount,
            FollowingCount = profile.FollowingCount,
            PostsCount = await GetPostsCountAsync(userId),
            IsFollowing = false,
            IsFollowedBy = false
        };

        // Check relationship with current user
        if (currentUserId.HasValue && currentUserId.Value != userId)
        {
            stats.IsFollowing = await IsFollowingAsync(currentUserId.Value, userId);
            stats.IsFollowedBy = await IsFollowingAsync(userId, currentUserId.Value);
        }

        return stats;
    }

    private async Task<int> GetPostsCountAsync(Guid userId)
    {
        try
        {
            var response = await _postCountRpcClient.GetPostCountAsync(userId);
            if (response?.Found == true)
            {
                return response.PostsCount;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch posts count for user {UserId}", userId);
        }

        return 0;
    }

    public async Task<List<FollowerListDto>> GetFollowersAsync(Guid userId, int skip = 0, int take = 50)
    {
        var followers = await _context.Follows
            .Where(f => f.FollowingId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .Skip(skip)
            .Take(take)
            .Join(
                _context.UserProfiles,
                follow => follow.FollowerId,
                profile => profile.UserId,
                (follow, profile) => new FollowerListDto
                {
                    UserId = profile.UserId,
                    DisplayName = profile.DisplayName,
                    AvatarUrl = profile.AvatarUrl,
                    FollowedAt = follow.CreatedAt
                })
            .ToListAsync();

        return followers;
    }

    public async Task<List<FollowerListDto>> GetFollowingAsync(Guid userId, int skip = 0, int take = 50)
    {
        var following = await _context.Follows
            .Where(f => f.FollowerId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .Skip(skip)
            .Take(take)
            .Join(
                _context.UserProfiles,
                follow => follow.FollowingId,
                profile => profile.UserId,
                (follow, profile) => new FollowerListDto
                {
                    UserId = profile.UserId,
                    DisplayName = profile.DisplayName,
                    AvatarUrl = profile.AvatarUrl,
                    FollowedAt = follow.CreatedAt
                })
            .ToListAsync();

        return following;
    }

    public async Task<List<FriendListOnlineDto>> GetFriendListsAsync(Guid userId, int skip = 0, int take = 20)
    {
        // Lấy những người userId đang follow
        var following = _context.Follows
            .Where(f => f.FollowerId == userId)
            .Select(f => f.FollowingId);

        // Lấy những người đang follow userId
        var followers = _context.Follows
            .Where(f => f.FollowingId == userId)
            .Select(f => f.FollowerId);

        // Bạn bè = giao nhau (follow lẫn nhau)
        var friendIds = following.Intersect(followers);

        var friends = await _context.UserProfiles
        .Where(p => friendIds.Contains(p.UserId))
        .OrderBy(p => p.DisplayName)
        .Skip(skip)
        .Take(take)
        .Select(p => new FriendListOnlineDto
        {
            UserId = p.UserId,
            DisplayName = p.DisplayName,
            AvatarUrl = p.AvatarUrl
        })
        .ToListAsync();

        return friends;
    }

    public async Task<List<SuggestedUserDto>> GetSuggestedUsersAsync(Guid currentUserId, int limit = 6)
    {
        if (limit <= 0) limit = 6;
        if (limit > 50) limit = 50;

        var alreadyFollowingIds = _context.Follows
            .Where(f => f.FollowerId == currentUserId)
            .Select(f => f.FollowingId);

        var blockedIds = _context.Blocks
            .Where(b => b.BlockerId == currentUserId || b.BlockedId == currentUserId)
            .Select(b => b.BlockerId == currentUserId ? b.BlockedId : b.BlockerId);

        var candidates = _context.UserProfiles
            .Where(p => p.UserId != currentUserId
                        && !p.IsBanned
                        && !alreadyFollowingIds.Contains(p.UserId)
                        && !blockedIds.Contains(p.UserId));

        // Số bạn chung = người tôi follow và cũng follow ứng viên (follow hai chiều là quan hệ bạn bè).
        var myFollowingIds = await _context.Follows
            .Where(f => f.FollowerId == currentUserId)
            .Select(f => f.FollowingId)
            .ToListAsync();

        var mutualCounts = await _context.Follows
            .Where(f => f.FollowerId != currentUserId && myFollowingIds.Contains(f.FollowerId))
            .GroupBy(f => f.FollowingId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count);

        var affinity = await _userAffinityRpcClient.GetAffinityAsync(currentUserId);
        var affinityScores = affinity?.Authors
            .ToDictionary(a => a.AuthorId, a => a.InteractionScore + a.HashtagScore)
            ?? new Dictionary<Guid, double>();

        var profiles = await candidates
            .Select(p => new
            {
                p.UserId,
                p.DisplayName,
                p.AvatarUrl,
                p.Bio,
                p.FollowersCount,
                p.CreatedAt
            })
            // Cắt ứng viên theo mức phổ biến để câu truy vấn có giới hạn; bạn chung và affinity
            // được cộng điểm sau đó nên người ít follower vẫn có thể vượt lên.
            .OrderByDescending(p => p.FollowersCount)
            .ThenByDescending(p => p.CreatedAt)
            .Take(SuggestionCandidateLimit)
            .ToListAsync();

        return profiles
            .Select(p =>
            {
                var mutual = mutualCounts.GetValueOrDefault(p.UserId);
                var affinityScore = affinityScores.GetValueOrDefault(p.UserId);
                var reason = mutual > 0
                    ? SuggestedReason.Mutual
                    : affinityScore > 0
                        ? SuggestedReason.Affinity
                        : SuggestedReason.Popular;
                var score = MutualWeight * Math.Log(1 + mutual)
                          + AffinityWeight * Math.Log(1 + affinityScore)
                          + PopularityWeight * Math.Log(1 + p.FollowersCount);

                return new
                {
                    Profile = p,
                    Mutual = mutual,
                    Reason = reason,
                    Score = score
                };
            })
            // Điểm bằng nhau thì ưu tiên người mới tham gia để họ không bị kẹt dưới danh sách mãi.
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Profile.CreatedAt)
            .Take(limit)
            .Select(x => new SuggestedUserDto
            {
                UserId = x.Profile.UserId,
                DisplayName = x.Profile.DisplayName,
                AvatarUrl = x.Profile.AvatarUrl,
                Bio = x.Profile.Bio,
                FollowersCount = x.Profile.FollowersCount,
                MutualCount = x.Mutual,
                IsFollowing = false,
                Reason = x.Reason
            })
            .ToList();
    }
}
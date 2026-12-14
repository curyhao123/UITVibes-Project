using Microsoft.EntityFrameworkCore;
using PostService.DTOs;
using PostService.Enums;
using PostService.Models;
using PostService.ServiceLayer.Interface;

namespace PostService.ServiceLayer.Implementation;

/// <summary>
/// Chuyển sở thích của một người dùng thành điểm theo từng tác giả để UserService xếp hạng gợi ý bạn bè.
/// Điểm tương tác lấy từ chính các tác giả người dùng đã like/comment/lưu/xem;
/// điểm hashtag lấy từ những tác giả đăng chủ đề người dùng quan tâm, kể cả khi chưa tương tác.
/// </summary>
public class UserAffinityService : IUserAffinityService
{
    private const int MaxAuthors = 50;
    private const int MaxTopicHashtags = 20;

    private readonly PostDbContext _context;
    private readonly IInterestProfileService _interestProfileService;

    public UserAffinityService(PostDbContext context, IInterestProfileService interestProfileService)
    {
        _context = context;
        _interestProfileService = interestProfileService;
    }

    public async Task<UserAffinityRpcResponse> GetAffinityAsync(Guid userId, DateTime at, CancellationToken ct = default)
    {
        var profile = await _interestProfileService.BuildAsync(userId, at, ct);

        var interaction = profile.AuthorAffinity
            .Where(a => a.Value > 0)
            .ToDictionary(a => a.Key, a => a.Value);

        var hashtag = await GetHashtagScoreByAuthorAsync(userId, profile, at, ct);

        var authors = interaction.Keys.Union(hashtag.Keys)
            .Select(id => new AuthorAffinityDto
            {
                AuthorId = id,
                InteractionScore = interaction.GetValueOrDefault(id),
                HashtagScore = hashtag.GetValueOrDefault(id)
            })
            .OrderByDescending(a => a.InteractionScore + a.HashtagScore)
            .Take(MaxAuthors)
            .ToList();

        return new UserAffinityRpcResponse { UserId = userId, Found = true, Authors = authors };
    }

    private async Task<Dictionary<Guid, double>> GetHashtagScoreByAuthorAsync(
        Guid userId, ForYouProfile profile, DateTime at, CancellationToken ct)
    {
        var topics = profile.HashtagAffinity
            .Where(h => h.Value > 0)
            .OrderByDescending(h => h.Value)
            .Take(MaxTopicHashtags)
            .ToDictionary(h => h.Key, h => h.Value);
        if (topics.Count == 0)
            return new Dictionary<Guid, double>();

        var since = at - ForYouRanker.Window;
        var hashtagIds = topics.Keys.ToList();
        var posts = await _context.PostHashtags.AsNoTracking()
            .Where(ph => hashtagIds.Contains(ph.HashtagId))
            .Join(_context.Posts.AsNoTracking().Where(p => !p.IsDeleted
                        && p.PostType == PostType.Original
                        && p.ModerationStatus == ModerationStatus.Approved
                        && p.Visibility == PostVisibility.Public
                        && p.UserId != userId
                        && p.CreatedAt >= since),
                ph => ph.PostId, p => p.Id, (ph, p) => new { ph.HashtagId, p.UserId })
            .ToListAsync(ct);

        var scores = new Dictionary<Guid, double>();
        foreach (var row in posts)
            scores[row.UserId] = scores.GetValueOrDefault(row.UserId) + topics[row.HashtagId];

        return scores;
    }
}

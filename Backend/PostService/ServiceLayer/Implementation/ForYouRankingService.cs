using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PostService.Configurations;
using PostService.DTOs;
using PostService.Enums;
using PostService.Models;
using PostService.ServiceLayer.Interface;

namespace PostService.ServiceLayer.Implementation;

public class ForYouRankingService : IForYouRankingService
{
    private readonly PostDbContext _context;
    private readonly IUserFollowRpcClient _userFollowRpcClient;
    private readonly IForYouCandidatesRpcClient _candidatesRpcClient;
    private readonly IInterestProfileService _interestProfileService;
    private readonly ForYouOptions _options;

    public ForYouRankingService(
        PostDbContext context,
        IUserFollowRpcClient userFollowRpcClient,
        IForYouCandidatesRpcClient candidatesRpcClient,
        IInterestProfileService interestProfileService,
        IOptions<ForYouOptions> options)
    {
        _context = context;
        _userFollowRpcClient = userFollowRpcClient;
        _candidatesRpcClient = candidatesRpcClient;
        _interestProfileService = interestProfileService;
        _options = options.Value;
    }

    public async Task<List<Guid>> RankAsync(Guid userId, IReadOnlyCollection<Guid> blockedUserIds, DateTime rankedAt)
    {
        var followingIds = await _userFollowRpcClient.GetFollowingIdsAsync(userId);
        var since = rankedAt - ForYouRanker.Window;
        var profile = _options.PersonalizationEnabled
            ? await _interestProfileService.BuildAsync(userId, rankedAt)
            : ForYouProfile.Empty;

        // Started before the recency query so the RPC round trip overlaps the database work.
        var semanticTask = profile.PostWeights.Count == 0
            ? Task.FromResult<IReadOnlyDictionary<Guid, double>?>(null)
            : _candidatesRpcClient.GetCandidatesAsync(new ForYouCandidatesRpcRequest
            {
                UserId = userId,
                Seeds = profile.PostWeights.Select(w => new ForYouSeedPost { PostId = w.Key, Weight = w.Value }).ToList(),
                FollowingIds = followingIds.ToArray(),
                BlockedUserIds = blockedUserIds.ToArray(),
                Since = since,
                Limit = ForYouRanker.SemanticCandidateLimit
            });

        var eligible = _context.Posts
            .AsNoTracking()
            .Where(p => !p.IsDeleted
                     && p.PostType == PostType.Original
                     && p.ModerationStatus == ModerationStatus.Approved
                     && p.UserId != userId
                     && !blockedUserIds.Contains(p.UserId)
                     && p.CreatedAt >= since
                     && p.CreatedAt <= rankedAt
                     && (p.Visibility == PostVisibility.Public
                         || (p.Visibility == PostVisibility.Followers && followingIds.Contains(p.UserId))));

        var candidates = await eligible
            .OrderByDescending(p => p.CreatedAt)
            .Take(ForYouRanker.CandidateLimit)
            .Select(p => new Candidate(p.Id, p.UserId, p.LikesCount, p.CommentsCount, p.CreatedAt))
            .ToListAsync();

        var similarity = await semanticTask ?? new Dictionary<Guid, double>();
        var recentIds = candidates.Select(c => c.Id).ToHashSet();
        var extraIds = similarity.Keys.Where(id => !recentIds.Contains(id)).ToList();
        if (extraIds.Count > 0)
        {
            candidates.AddRange(await eligible
                .Where(p => extraIds.Contains(p.Id))
                .Select(p => new Candidate(p.Id, p.UserId, p.LikesCount, p.CommentsCount, p.CreatedAt))
                .ToListAsync());
        }

        var baseOrder = candidates
            .Select(c => (c.Id, c.CreatedAt, Score: ForYouRanker.Score(c.LikesCount, c.CommentsCount, c.CreatedAt, rankedAt)))
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.CreatedAt)
            .ToList();

        if (!_options.PersonalizationEnabled)
            return baseOrder.Select(c => c.Id).ToList();

        var followed = followingIds.ToHashSet();
        var candidateIds = candidates.Select(c => c.Id).ToList();
        var hashtagsByPost = profile.HashtagAffinity.Count == 0
            ? []
            : (await _context.PostHashtags
                .AsNoTracking()
                .Where(ph => candidateIds.Contains(ph.PostId))
                .Select(ph => new { ph.PostId, ph.HashtagId })
                .ToListAsync())
                .GroupBy(ph => ph.PostId)
                .ToDictionary(g => g.Key, g => g.Select(ph => ph.HashtagId).ToList());

        var authorByPost = candidates.ToDictionary(c => c.Id, c => c.UserId);
        var personalized = baseOrder
            .Select(c => (c.Id, c.CreatedAt, Score: ForYouRanker.Personalize(
                c.Score,
                authorByPost[c.Id],
                hashtagsByPost.GetValueOrDefault(c.Id) ?? [],
                followed.Contains(authorByPost[c.Id]),
                similarity.GetValueOrDefault(c.Id),
                profile,
                _options)))
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.CreatedAt)
            .Select(c => c.Id)
            .ToList();

        return ForYouRanker.Diversify(personalized, baseOrder.Select(c => c.Id).ToList(), authorByPost);
    }

    private sealed record Candidate(Guid Id, Guid UserId, int LikesCount, int CommentsCount, DateTime CreatedAt);
}

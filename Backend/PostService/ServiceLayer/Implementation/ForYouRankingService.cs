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
    private readonly ForYouOptions _options;

    public ForYouRankingService(
        PostDbContext context,
        IUserFollowRpcClient userFollowRpcClient,
        IForYouCandidatesRpcClient candidatesRpcClient,
        IOptions<ForYouOptions> options)
    {
        _context = context;
        _userFollowRpcClient = userFollowRpcClient;
        _candidatesRpcClient = candidatesRpcClient;
        _options = options.Value;
    }

    public async Task<List<Guid>> RankAsync(Guid userId, IReadOnlyCollection<Guid> blockedUserIds, DateTime rankedAt)
    {
        var followingIds = await _userFollowRpcClient.GetFollowingIdsAsync(userId);
        var since = rankedAt - ForYouRanker.Window;
        var profile = _options.PersonalizationEnabled ? await BuildProfileAsync(userId, rankedAt) : ForYouProfile.Empty;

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

    private async Task<ForYouProfile> BuildProfileAsync(Guid userId, DateTime rankedAt)
    {
        var since = rankedAt - ForYouRanker.ProfileWindow;
        var limit = ForYouRanker.ProfileInteractionLimit;

        var likes = await _context.Likes.AsNoTracking()
            .Where(l => l.UserId == userId && l.CreatedAt >= since && l.CreatedAt <= rankedAt)
            .OrderByDescending(l => l.CreatedAt).Take(limit)
            .Select(l => new { l.PostId, l.CreatedAt })
            .ToListAsync();
        var comments = await _context.Comments.AsNoTracking()
            .Where(c => c.UserId == userId && !c.IsDeleted && c.CreatedAt >= since && c.CreatedAt <= rankedAt)
            .OrderByDescending(c => c.CreatedAt).Take(limit)
            .Select(c => new { c.PostId, c.CreatedAt })
            .ToListAsync();
        var bookmarks = await _context.Bookmarks.AsNoTracking()
            .Where(b => b.UserId == userId && b.CreatedAt >= since && b.CreatedAt <= rankedAt)
            .OrderByDescending(b => b.CreatedAt).Take(limit)
            .Select(b => new { b.PostId, b.CreatedAt })
            .ToListAsync();
        var reposts = await _context.Posts.AsNoTracking()
            .Where(p => p.UserId == userId && p.PostType == PostType.Repost && p.OriginalPostId != null
                     && !p.IsDeleted && p.CreatedAt >= since && p.CreatedAt <= rankedAt)
            .OrderByDescending(p => p.CreatedAt).Take(limit)
            .Select(p => new { PostId = p.OriginalPostId!.Value, p.CreatedAt })
            .ToListAsync();

        var views = await _context.PostViews.AsNoTracking()
            .Where(v => v.UserId == userId && v.DwellMs >= ForYouRanker.MinDwellMs && v.ViewedAt >= since && v.ViewedAt <= rankedAt)
            .OrderByDescending(v => v.ViewedAt).Take(ForYouRanker.ProfileViewLimit)
            .Select(v => new { v.PostId, v.DwellMs, v.ViewedAt })
            .ToListAsync();

        var interactions = likes.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.LikeWeight))
            .Concat(comments.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.CommentWeight)))
            .Concat(bookmarks.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.BookmarkWeight)))
            .Concat(reposts.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.RepostWeight)))
            .OrderByDescending(x => x.CreatedAt)
            .Take(limit)
            .Concat(views.Select(x => (x.PostId, CreatedAt: x.ViewedAt, Weight: ForYouRanker.DwellWeight(x.DwellMs))))
            .Select(x => (x.PostId, Weight: x.Weight * ForYouRanker.InteractionDecay(x.CreatedAt, rankedAt)))
            .ToList();

        if (interactions.Count == 0)
            return ForYouProfile.Empty;

        var postIds = interactions.Select(x => x.PostId).Distinct().ToList();
        var authorByPost = await _context.Posts.AsNoTracking()
            .Where(p => postIds.Contains(p.Id) && p.UserId != userId)
            .Select(p => new { p.Id, p.UserId })
            .ToDictionaryAsync(p => p.Id, p => p.UserId);
        var hashtagPairs = await _context.PostHashtags.AsNoTracking()
            .Where(ph => postIds.Contains(ph.PostId))
            .Select(ph => new { ph.PostId, ph.HashtagId })
            .ToListAsync();
        var hashtagsByPost = hashtagPairs.ToLookup(ph => ph.PostId, ph => ph.HashtagId);

        var authorAffinity = new Dictionary<Guid, double>();
        var hashtagAffinity = new Dictionary<Guid, double>();
        var postWeights = new Dictionary<Guid, double>();
        foreach (var (postId, weight) in interactions)
        {
            if (authorByPost.TryGetValue(postId, out var authorId))
            {
                authorAffinity[authorId] = authorAffinity.GetValueOrDefault(authorId) + weight;
                postWeights[postId] = postWeights.GetValueOrDefault(postId) + weight;
            }
            foreach (var hashtagId in hashtagsByPost[postId])
                hashtagAffinity[hashtagId] = hashtagAffinity.GetValueOrDefault(hashtagId) + weight;
        }

        return new ForYouProfile(authorAffinity, hashtagAffinity, postWeights);
    }

    private sealed record Candidate(Guid Id, Guid UserId, int LikesCount, int CommentsCount, DateTime CreatedAt);
}

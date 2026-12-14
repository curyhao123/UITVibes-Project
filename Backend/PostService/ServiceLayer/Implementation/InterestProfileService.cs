using Microsoft.EntityFrameworkCore;
using PostService.DTOs;
using PostService.Enums;
using PostService.Models;
using PostService.ServiceLayer.Interface;

namespace PostService.ServiceLayer.Implementation;

/// <summary>
/// Dựng sở thích của một người dùng từ like, comment, bookmark, repost và thời gian xem gần đây.
/// Dùng chung cho xếp hạng For You và gợi ý bạn bè.
/// </summary>
public class InterestProfileService : IInterestProfileService
{
    private readonly PostDbContext _context;

    public InterestProfileService(PostDbContext context)
    {
        _context = context;
    }

    public async Task<ForYouProfile> BuildAsync(Guid userId, DateTime at, CancellationToken ct = default)
    {
        var since = at - ForYouRanker.ProfileWindow;
        var limit = ForYouRanker.ProfileInteractionLimit;

        var likes = await _context.Likes.AsNoTracking()
            .Where(l => l.UserId == userId && l.CreatedAt >= since && l.CreatedAt <= at)
            .OrderByDescending(l => l.CreatedAt).Take(limit)
            .Select(l => new { l.PostId, l.CreatedAt })
            .ToListAsync(ct);
        var comments = await _context.Comments.AsNoTracking()
            .Where(c => c.UserId == userId && !c.IsDeleted && c.CreatedAt >= since && c.CreatedAt <= at)
            .OrderByDescending(c => c.CreatedAt).Take(limit)
            .Select(c => new { c.PostId, c.CreatedAt })
            .ToListAsync(ct);
        var bookmarks = await _context.Bookmarks.AsNoTracking()
            .Where(b => b.UserId == userId && b.CreatedAt >= since && b.CreatedAt <= at)
            .OrderByDescending(b => b.CreatedAt).Take(limit)
            .Select(b => new { b.PostId, b.CreatedAt })
            .ToListAsync(ct);
        var reposts = await _context.Posts.AsNoTracking()
            .Where(p => p.UserId == userId && p.PostType == PostType.Repost && p.OriginalPostId != null
                     && !p.IsDeleted && p.CreatedAt >= since && p.CreatedAt <= at)
            .OrderByDescending(p => p.CreatedAt).Take(limit)
            .Select(p => new { PostId = p.OriginalPostId!.Value, p.CreatedAt })
            .ToListAsync(ct);

        var views = await _context.PostViews.AsNoTracking()
            .Where(v => v.UserId == userId && v.DwellMs >= ForYouRanker.MinDwellMs && v.ViewedAt >= since && v.ViewedAt <= at)
            .OrderByDescending(v => v.ViewedAt).Take(ForYouRanker.ProfileViewLimit)
            .Select(v => new { v.PostId, v.DwellMs, v.ViewedAt })
            .ToListAsync(ct);

        var interactions = likes.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.LikeWeight))
            .Concat(comments.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.CommentWeight)))
            .Concat(bookmarks.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.BookmarkWeight)))
            .Concat(reposts.Select(x => (x.PostId, x.CreatedAt, Weight: ForYouRanker.RepostWeight)))
            .OrderByDescending(x => x.CreatedAt)
            .Take(limit)
            .Concat(views.Select(x => (x.PostId, CreatedAt: x.ViewedAt, Weight: ForYouRanker.DwellWeight(x.DwellMs))))
            .Select(x => (x.PostId, Weight: x.Weight * ForYouRanker.InteractionDecay(x.CreatedAt, at)))
            .ToList();

        if (interactions.Count == 0)
            return ForYouProfile.Empty;

        var postIds = interactions.Select(x => x.PostId).Distinct().ToList();
        var authorByPost = await _context.Posts.AsNoTracking()
            .Where(p => postIds.Contains(p.Id) && p.UserId != userId)
            .Select(p => new { p.Id, p.UserId })
            .ToDictionaryAsync(p => p.Id, p => p.UserId, ct);
        var hashtagPairs = await _context.PostHashtags.AsNoTracking()
            .Where(ph => postIds.Contains(ph.PostId))
            .Select(ph => new { ph.PostId, ph.HashtagId })
            .ToListAsync(ct);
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
}

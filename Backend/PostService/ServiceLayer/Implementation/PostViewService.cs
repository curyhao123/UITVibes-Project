using Microsoft.EntityFrameworkCore;
using PostService.DTOs;
using PostService.Enums;
using PostService.Models;
using PostService.ServiceLayer.Interface;

namespace PostService.ServiceLayer.Implementation;

public class PostViewService : IPostViewService
{
    public const int MaxViewsPerRequest = 50;
    // Caps one report and the running total so a post left open on screen cannot dominate the profile.
    public const int MaxDwellMsPerView = 60_000;
    public const int MaxTotalDwellMs = 300_000;

    private readonly PostDbContext _context;
    private readonly ILogger<PostViewService> _logger;

    public PostViewService(PostDbContext context, ILogger<PostViewService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task RecordViewsAsync(Guid userId, IReadOnlyCollection<PostViewEntry> views)
    {
        if (views.Count > MaxViewsPerRequest)
            throw new ArgumentException($"At most {MaxViewsPerRequest} views per request");

        var dwellByPost = views
            .Where(v => v.DwellMs > 0)
            .GroupBy(v => v.PostId)
            .ToDictionary(g => g.Key, g => Math.Min(g.Sum(v => Math.Min(v.DwellMs, MaxDwellMsPerView)), MaxTotalDwellMs));
        if (dwellByPost.Count == 0)
            return;

        var postIds = dwellByPost.Keys.ToList();
        var validIds = await _context.Posts.AsNoTracking()
            .Where(p => postIds.Contains(p.Id) && !p.IsDeleted && p.UserId != userId
                     && p.ModerationStatus == ModerationStatus.Approved)
            .Select(p => p.Id)
            .ToListAsync();
        if (validIds.Count == 0)
            return;

        var existing = await _context.PostViews
            .Where(v => v.UserId == userId && validIds.Contains(v.PostId))
            .ToDictionaryAsync(v => v.PostId);

        var now = DateTime.UtcNow;
        foreach (var postId in validIds)
        {
            var dwellMs = dwellByPost[postId];
            if (existing.TryGetValue(postId, out var view))
            {
                view.DwellMs = Math.Min(view.DwellMs + dwellMs, MaxTotalDwellMs);
                view.ViewedAt = now;
            }
            else
            {
                _context.PostViews.Add(new PostView
                {
                    Id = Guid.NewGuid(),
                    PostId = postId,
                    UserId = userId,
                    DwellMs = dwellMs,
                    ViewedAt = now
                });
            }
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // A concurrent batch for the same user inserted the row first; this batch's dwell is dropped.
            _logger.LogWarning(ex, "Concurrent post view write for user {UserId}", userId);
        }
    }
}

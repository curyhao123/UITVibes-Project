using Microsoft.EntityFrameworkCore;
using PostService.DTOs;
using PostService.Messaging.Interface;
using PostService.Models;
using PostService.ServiceLayer.Interface;
using System.Text.RegularExpressions;
using PostService.Enums;

namespace PostService.ServiceLayer.Implementation;

public class PostService : IPostService
{
    private readonly PostDbContext _context;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly IUserFollowRpcClient _userFollowRpcClient;
    private readonly ILogger<PostService> _logger;
    private readonly IPostLikedPublisher _postLikedPublisher;
    private readonly IUserProfileRpcClient _userProfileRpcClient;
    private readonly IRepostService _repostService;
    private readonly IPostMentionedPublisher _postMentionedPublisher;
    private readonly IModerationEnqueuer _moderationEnqueuer;
    private readonly IModerationReportService _moderationReportService;
    private readonly IUserBlockRpcClient _userBlockRpcClient;
    private readonly IForYouSnapshotStore _forYouSnapshotStore;
    private readonly IForYouRankingService _forYouRankingService;
    public PostService(
        PostDbContext context,
        ICloudinaryService cloudinaryService,
        IUserFollowRpcClient userFollowRpcClient,
        ILogger<PostService> logger,
        IPostLikedPublisher postLikedPublisher,
        IUserProfileRpcClient userProfileRpcClient,
        IRepostService repostService,
        IPostMentionedPublisher postMentionedPublisher,
        IModerationEnqueuer moderationEnqueuer,
        IModerationReportService moderationReportService,
        IUserBlockRpcClient userBlockRpcClient,
        IForYouSnapshotStore forYouSnapshotStore,
        IForYouRankingService forYouRankingService)
    {
        _context = context;
        _cloudinaryService = cloudinaryService;
        _userFollowRpcClient = userFollowRpcClient;
        _logger = logger;
        _postLikedPublisher = postLikedPublisher;
        _userProfileRpcClient = userProfileRpcClient;
        _repostService = repostService;
        _postMentionedPublisher = postMentionedPublisher;
        _moderationEnqueuer = moderationEnqueuer;
        _moderationReportService = moderationReportService;
        _userBlockRpcClient = userBlockRpcClient;
        _forYouSnapshotStore = forYouSnapshotStore;
        _forYouRankingService = forYouRankingService;
    }

    public async Task<PostDto> CreatePostAsync(Guid userId, CreatePostRequest request)
    {
        var post = new Post
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Content = request.Content,
            Location = request.Location,
            Visibility = (PostVisibility)request.Visibility,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            PostType = PostType.Original,
            ModerationStatus = ModerationStatus.Pending,
        };

        _context.Posts.Add(post);


        // ✅ Add media to post
        if (request.Media != null && request.Media.Any())
        {
            foreach (var mediaRequest in request.Media)
            {
                var postMedia = new PostMedia
                {
                    Id = Guid.NewGuid(),
                    PostId = post.Id, // ✅ Set FK
                    Type = (MediaType)mediaRequest.Type,
                    Url = mediaRequest.Url,
                    PublicId = mediaRequest.PublicId,
                    ThumbnailUrl = mediaRequest.ThumbnailUrl,
                    DisplayOrder = mediaRequest.DisplayOrder,
                    Width = mediaRequest.Width,
                    Height = mediaRequest.Height,
                    Duration = mediaRequest.Duration,
                    CreatedAt = DateTime.UtcNow
                };

                post.Media.Add(postMedia);
            }
        }

        // Extract and save hashtags
        var hashtags = ExtractHashtags(request.Content);
        await ProcessHashtagsAsync(post, hashtags);

        // Extract and save mentions
        var mentions = ExtractMentions(request.Content);
        await ProcessMentionsAsync(post, mentions);

        await _context.SaveChangesAsync();

        // Đưa bài vào hàng đợi kiểm duyệt (bài chỉ hiển thị công khai sau khi được duyệt).
        await _moderationEnqueuer.EnqueueAsync(
            ModerationTargetType.Post,
            post.Id,
            post.Content,
            status => post.ModerationStatus = status);

        _logger.LogInformation("Created post {PostId} with {MediaCount} media items by user {UserId}",
            post.Id, post.Media.Count, userId);

        return await GetPostByIdAsync(post.Id, userId);
    }

    public async Task<PostDto> GetPostByIdAsync(Guid postId, Guid? currentUserId = null)
    {
        var post = await _context.Posts
            .Include(p => p.Media)
            .Include(p => p.Hashtags).ThenInclude(ph => ph.Hashtag)
            .Include(p => p.Mentions)
            .Include(p => p.OriginalPost).ThenInclude(op => op!.Media)
            .FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted && (p.UserId == currentUserId || p.ModerationStatus == ModerationStatus.Approved));

        if (post == null)
            throw new KeyNotFoundException("Post not found");

        return await MapToDto(post, currentUserId);
    }

    public async Task<List<PostDto>> GetUserPostsAsync(Guid userId, Guid? currentUserId = null, int skip = 0, int take = 20)
    {
        var posts = await _context.Posts
            .Where(p => p.UserId == userId && !p.IsDeleted && p.PostType == PostType.Original && p.Visibility != PostVisibility.Hidden && (p.UserId == currentUserId || p.ModerationStatus == ModerationStatus.Approved))
            .Include(p => p.Media)
            .Include(p => p.Hashtags).ThenInclude(ph => ph.Hashtag)
            .Include(p => p.Mentions)
            .OrderByDescending(p => p.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        return await MapToDtosAsync(posts, currentUserId, followingIds: null);
    }

    public async Task<List<PostSearchPreviewDto>> GetSearchPreviewsAsync(
        IReadOnlyList<Guid> postIds, IReadOnlyList<Guid> reelIds, Guid? currentUserId = null)
    {
        var previews = new List<PostSearchPreviewDto>();

        // Người xem chỉ được thấy ảnh của bài mình có quyền xem:
        // Public (ai cũng thấy), Followers (mình theo tác giả), hoặc bài của chính mình.
        // SearchService đã lọc quyền xem trước khi trả kết quả, nhưng endpoint này
        // là HTTP API công khai nên phải tự kiểm tra lại — không được lộ ảnh bài
        // Followers-only cho người không theo tác giả.
        var followingIds = new HashSet<Guid>();
        if (currentUserId.HasValue)
        {
            var ids = await _userFollowRpcClient.GetFollowingIdsAsync(currentUserId.Value);
            followingIds = new HashSet<Guid>(ids);
        }

        if (postIds.Count > 0)
        {
            var posts = await _context.Posts
                .Where(p => postIds.Contains(p.Id) && !p.IsDeleted
                            && p.PostType == PostType.Original
                            && p.Visibility != PostVisibility.Hidden
                            && (p.UserId == currentUserId
                                || p.ModerationStatus == ModerationStatus.Approved))
                .Include(p => p.Media)
                .ToListAsync();

            previews.AddRange(
                posts
                    .Where(p => CanViewPost(p, currentUserId, followingIds))
                    .Select(p => new PostSearchPreviewDto
                    {
                        Id = p.Id,
                        TargetType = 1, // Post
                        ThumbnailUrl = p.Media
                            .Where(m => m.Type == MediaType.Image)
                            .OrderBy(m => m.DisplayOrder)
                            .Select(m => m.Url)
                            .FirstOrDefault()
                            ?? p.Media.OrderBy(m => m.DisplayOrder).Select(m => m.Url).FirstOrDefault(),
                        LikesCount = p.LikesCount
                    }));
        }

        if (reelIds.Count > 0)
        {
            var reels = await _context.Reels
                .Where(r => reelIds.Contains(r.Id)
                            && (r.UserId == currentUserId || r.ModerationStatus == ModerationStatus.Approved))
                .ToListAsync();

            // Reel không lưu cột like-count sẵn nên phải đếm từ bảng liên kết.
            var likeCounts = await _context.ReelLikes
                .Where(l => reelIds.Contains(l.ReelId))
                .GroupBy(l => l.ReelId)
                .Select(g => new { ReelId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.ReelId, x => x.Count);

            previews.AddRange(reels.Select(r => new PostSearchPreviewDto
            {
                Id = r.Id,
                TargetType = 2, // Reel
                ThumbnailUrl = r.ThumbnailUrl,
                LikesCount = likeCounts.GetValueOrDefault(r.Id, 0)
            }));
        }

        return previews;
    }

    /// <summary>Kiểm tra người xem có quyền thấy bài hay không (dùng cho preview ảnh).</summary>
    private static bool CanViewPost(Post post, Guid? currentUserId, HashSet<Guid> followingIds)
    {
        if (currentUserId.HasValue && post.UserId == currentUserId.Value)
            return true;

        return post.Visibility switch
        {
            PostVisibility.Public => true,
            PostVisibility.Followers => currentUserId.HasValue && followingIds.Contains(post.UserId),
            _ => false
        };
    }

    public async Task<List<PostDto>> GetFeedAsync(Guid userId, int skip = 0, int take = 20)
    {
        // Get IDs of users the current user follows
        var followingIds = await _userFollowRpcClient.GetFollowingIdsAsync(userId);
        var authorIds = followingIds.Append(userId).ToList();

        var posts = await _context.Posts
            .Where(p => !p.IsDeleted
                     && p.PostType == PostType.Original
                     && p.Visibility != PostVisibility.Hidden
                     && authorIds.Contains(p.UserId)
                     && (p.UserId == userId || p.ModerationStatus == ModerationStatus.Approved))
            .Include(p => p.Media)
            .Include(p => p.Hashtags).ThenInclude(ph => ph.Hashtag)
            .Include(p => p.Mentions)
            .OrderByDescending(p => p.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        return await MapToDtosAsync(posts, userId, followingIds);
    }

    public async Task<List<PostDto>> GetForYouFeedAsync(Guid userId, int skip = 0, int take = 20, DateTime? asOf = null)
    {
        var now = DateTime.UtcNow;
        var snapshotAt = asOf?.ToUniversalTime();
        // Clamp so a client clock running ahead cannot pull in posts from the future.
        var rankedAt = snapshotAt is { } requested && requested < now ? requested : now;

        var followingTask = _userFollowRpcClient.GetFollowingIdsAsync(userId);
        var blockedIds = await _userBlockRpcClient.GetBlockRelatedUserIdsAsync(userId);
        if (blockedIds is null)
            _logger.LogWarning("For You feed served without block filtering for user {UserId}", userId);
        var blocked = blockedIds ?? [];

        var rankedIds = snapshotAt is { } key ? await _forYouSnapshotStore.GetAsync(userId, key) : null;
        if (rankedIds is null)
        {
            rankedIds = await _forYouRankingService.RankAsync(userId, blocked, rankedAt);
            if (snapshotAt is { } saveKey)
                await _forYouSnapshotStore.SaveAsync(userId, saveKey, rankedIds);
        }

        var pageIds = rankedIds.Skip(skip).Take(take).ToList();

        // The snapshot can outlive a delete, takedown or new block, so re-check those per page.
        var posts = await _context.Posts
            .Where(p => pageIds.Contains(p.Id)
                     && !p.IsDeleted
                     && p.ModerationStatus == ModerationStatus.Approved
                     && !blocked.Contains(p.UserId))
            .Include(p => p.Media)
            .Include(p => p.Hashtags).ThenInclude(ph => ph.Hashtag)
            .Include(p => p.Mentions)
            .ToListAsync();
        var byId = posts.ToDictionary(p => p.Id);
        var ordered = pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();

        return await MapToDtosAsync(ordered, userId, await followingTask);
    }

    public async Task<PostDto> UpdatePostAsync(Guid postId, Guid userId, UpdatePostRequest request)
    {
        var post = await _context.Posts
            .Include(p => p.Hashtags)
            .Include(p => p.Mentions)
            .Include(p => p.Media)
            .FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);

        if (post == null)
            throw new KeyNotFoundException("Post not found");

        if (post.UserId != userId)
            throw new UnauthorizedAccessException("You can only edit your own posts");

        var newContent = request.Content ?? string.Empty;

        // Chỉ nội dung mới được coi là "nội dung mới" — nếu không, việc sửa bài đã
        // duyệt (ví dụ chỉ đổi quyền hiển thị) sẽ kéo bài về Pending và làm nó
        // biến mất khỏi feed cho tới khi AI duyệt lại.
        var contentChanged = !string.Equals(
            post.Content?.Trim(),
            newContent.Trim(),
            StringComparison.Ordinal);

        post.Content = newContent;

        // Location = null → giữ nguyên; chuỗi rỗng → xoá địa điểm.
        if (request.Location != null)
            post.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location;

        // Visibility = null → giữ nguyên quyền hiện tại.
        if (request.Visibility.HasValue)
            post.Visibility = (PostVisibility)request.Visibility.Value;

        post.UpdatedAt = DateTime.UtcNow;

        // Update hashtags
        _context.PostHashtags.RemoveRange(post.Hashtags);
        var hashtags = ExtractHashtags(newContent);
        await ProcessHashtagsAsync(post, hashtags);

        // Update mentions
        _context.PostMentions.RemoveRange(post.Mentions);
        var mentions = ExtractMentions(newContent);
        await ProcessMentionsAsync(post, mentions);

        await _context.SaveChangesAsync();

        if (contentChanged)
        {
            // Nội dung đã thay đổi → bài phải được kiểm duyệt lại từ đầu.
            // Đây cũng là cửa vào cho tác giả "resubmit" một bài bị từ chối:
            // bài trở lại Pending và bị ẩn khỏi feed cho tới khi có quyết định mới.
            await _moderationEnqueuer.ResubmitAsync(
                ModerationTargetType.Post,
                post.Id,
                post.Content,
                status =>
                {
                    post.ModerationStatus = status;
                    post.ModeratedAt = status == ModerationStatus.Pending ? null : DateTime.UtcNow;
                });

            _logger.LogInformation("Updated post {PostId} and resubmitted it for moderation", postId);
        }
        else
        {
            _logger.LogInformation("Updated post {PostId} without content change — moderation status kept", postId);
        }

        return await GetPostByIdAsync(postId, userId);
    }

    public async Task DeletePostAsync(Guid postId, Guid userId)
    {
        var post = await _context.Posts
            .Include(p => p.Media)
            .FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);

        if (post == null)
            throw new KeyNotFoundException("Post not found");

        if (post.UserId != userId)
            throw new UnauthorizedAccessException("You can only delete your own posts");

        // ✅ Delete media from Cloudinary
        foreach (var media in post.Media)
        {
            if (!string.IsNullOrEmpty(media.PublicId))
            {
                await _cloudinaryService.DeleteMediaAsync(media.PublicId);
            }
        }

        post.IsDeleted = true;
        post.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        _logger.LogInformation("Deleted post {PostId} and {MediaCount} media items", postId, post.Media.Count);
    }

    /// <summary>
    /// Upload media to Cloudinary and return metadata (doesn't save to DB)
    /// Client will include this metadata in CreatePostRequest
    /// </summary>
    public async Task<MediaUploadResponse> UploadMediaAsync(IFormFile file)
    {
        var contentType = file.ContentType.ToLower();
        var isVideo = contentType.StartsWith("video/");

        if (isVideo)
        {
            var (url, thumbnailUrl, publicId, duration) = await _cloudinaryService.UploadVideoAsync(file, "uitvibes/posts");

            return new MediaUploadResponse
            {
                Url = url,
                PublicId = publicId,
                ThumbnailUrl = thumbnailUrl,
                Type = MediaTypeDto.Video,
                Duration = duration
            };
        }
        else
        {
            var (url, publicId, width, height) = await _cloudinaryService.UploadImageAsync(file, "uitvibes/posts");

            return new MediaUploadResponse
            {
                Url = url,
                PublicId = publicId,
                Type = MediaTypeDto.Image,
                Width = width,
                Height = height
            };
        }
    }

    // Helper methods
    private List<string> ExtractHashtags(string content)
    {
        var regex = new Regex(@"#(\w+)", RegexOptions.IgnoreCase);
        var matches = regex.Matches(content);
        return matches.Select(m => m.Groups[1].Value.ToLower()).Distinct().ToList();
    }

    private List<string> ExtractMentions(string content)
    {
        var regex = new Regex(@"@(\w+)", RegexOptions.IgnoreCase);
        var matches = regex.Matches(content);
        return matches.Select(m => m.Groups[1].Value.ToLower()).Distinct().ToList();
    }

    private async Task ProcessHashtagsAsync(Post post, List<string> hashtagNames)
    {
        foreach (var name in hashtagNames)
        {
            var normalizedName = name.ToLower();
            var hashtag = await _context.Hashtags.FirstOrDefaultAsync(h => h.NormalizedName == normalizedName);

            if (hashtag == null)
            {
                hashtag = new Hashtag
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    NormalizedName = normalizedName,
                    UsageCount = 1,
                    CreatedAt = DateTime.UtcNow,
                    LastUsedAt = DateTime.UtcNow
                };
                _context.Hashtags.Add(hashtag);
            }
            else
            {
                hashtag.UsageCount++;
                hashtag.LastUsedAt = DateTime.UtcNow;
            }

            post.Hashtags.Add(new PostHashtag
            {
                PostId = post.Id,
                HashtagId = hashtag.Id,
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    private async Task ProcessMentionsAsync(Post post, List<string> usernames)
    {
        if (usernames.Count == 0)
        {
            return;
        }

        var mentionerProfile = await _userProfileRpcClient.GetProfileAsync(post.UserId);
        var mentionerName = mentionerProfile?.Found == true ? mentionerProfile.DisplayName : "Someone";


        foreach (var username in usernames)
        {
            var mentionedUserResult = await _userProfileRpcClient.GetProfileAsync(username);
            if (mentionedUserResult?.Found != true || mentionedUserResult.UserId == Guid.Empty)
            {
                continue;
            }

            if (mentionedUserResult.UserId == post.UserId)
            {
                continue;
            }

            var mention = new PostMention
            {
                Id = Guid.NewGuid(),
                PostId = post.Id,
                MentionedUserId = mentionedUserResult.UserId,
                StartPosition = 0,
                Length = username.Length,
                CreatedAt = DateTime.UtcNow
            };

            post.Mentions.Add(mention);

            await _postMentionedPublisher.PublishAsync(new PostMentionedEvent(
                mentionedUserResult.UserId,
                post.UserId,
                mentionerName,
                post.Id));
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// Maps a page of posts with three status queries for the whole page instead of three per post.
    /// Authors are attached only when the viewer's follow list is known, so the follow flag is never wrong.
    /// </summary>
    private async Task<List<PostDto>> MapToDtosAsync(IReadOnlyList<Post> posts, Guid? currentUserId, IReadOnlyCollection<Guid>? followingIds)
    {
        var all = posts.Concat(posts.Where(p => p.OriginalPost != null).Select(p => p.OriginalPost!)).ToList();
        var postIds = all.Select(p => p.Id).Distinct().ToList();
        var authorsTask = followingIds is null
            ? Task.FromResult<IReadOnlyDictionary<Guid, UserProfileSummaryDto>?>(null)
            : _userProfileRpcClient.GetProfilesAsync(all.Select(p => p.UserId).Distinct().ToList());

        HashSet<Guid> liked = [], bookmarked = [], reposted = [];
        if (currentUserId is { } viewerId && postIds.Count > 0)
        {
            liked = (await _context.Likes
                .Where(l => l.UserId == viewerId && postIds.Contains(l.PostId))
                .Select(l => l.PostId)
                .ToListAsync()).ToHashSet();
            bookmarked = (await _context.Bookmarks
                .Where(b => b.UserId == viewerId && postIds.Contains(b.PostId))
                .Select(b => b.PostId)
                .ToListAsync()).ToHashSet();
            reposted = (await _context.Posts
                .Where(p => p.UserId == viewerId
                         && p.PostType == PostType.Repost
                         && !p.IsDeleted
                         && p.OriginalPostId != null
                         && postIds.Contains(p.OriginalPostId.Value))
                .Select(p => p.OriginalPostId!.Value)
                .ToListAsync()).ToHashSet();
        }

        var context = new PostMapContext(
            liked, bookmarked, reposted, await authorsTask, followingIds?.ToHashSet() ?? []);

        var dtos = new List<PostDto>(posts.Count);
        foreach (var post in posts)
            dtos.Add(await MapToDto(post, currentUserId, context));
        return dtos;
    }

    private sealed record PostMapContext(
        HashSet<Guid> Liked,
        HashSet<Guid> Bookmarked,
        HashSet<Guid> Reposted,
        IReadOnlyDictionary<Guid, UserProfileSummaryDto>? Authors,
        HashSet<Guid> Following);

    private async Task<PostDto> MapToDto(Post post, Guid? currentUserId, PostMapContext? context = null)
    {
        var dto = new PostDto
        {
            Id = post.Id,
            UserId = post.UserId,
            Content = post.Content,
            PostType = post.PostType,
            Visibility = (PostVisibilityDto)post.Visibility,
            Location = post.Location,
            LikesCount = post.LikesCount,
            CommentsCount = post.CommentsCount,
            SharesCount = post.SharesCount,
            ViewsCount = post.ViewsCount,
            RepostCount = post.RepostCount,
            OriginalPostId = post.OriginalPostId,
            ModerationStatus = post.ModerationStatus,
            CreatedAt = post.CreatedAt,
            UpdatedAt = post.UpdatedAt,
            Media = post.Media.OrderBy(m => m.DisplayOrder).Select(m => new PostMediaDto
            {
                Id = m.Id,
                Type = (MediaTypeDto)m.Type,
                Url = m.Url,
                ThumbnailUrl = m.ThumbnailUrl,
                DisplayOrder = m.DisplayOrder,
                Width = m.Width,
                Height = m.Height,
                Duration = m.Duration
            }).ToList(),
            Hashtags = post.Hashtags.Select(ph => ph.Hashtag.Name).ToList(),
            MentionedUserIds = post.Mentions.Select(m => m.MentionedUserId).ToList()
        };

        if (context is not null)
        {
            dto.IsLikedByCurrentUser = context.Liked.Contains(post.Id);
            dto.IsBookmarkedByCurrentUser = context.Bookmarked.Contains(post.Id);
            dto.IsRepostedByCurrentUser = context.Reposted.Contains(post.Id);
            if (context.Authors?.TryGetValue(post.UserId, out var author) == true)
            {
                dto.Author = new PostAuthorDto
                {
                    UserId = author.UserId,
                    DisplayName = author.DisplayName,
                    FullName = author.FullName,
                    AvatarUrl = author.AvatarUrl,
                    IsFollowedByCurrentUser = context.Following.Contains(author.UserId)
                };
            }
        }
        else if (currentUserId.HasValue)
        {
            dto.IsLikedByCurrentUser = await _context.Likes
                .AnyAsync(l => l.PostId == post.Id && l.UserId == currentUserId.Value);

            dto.IsBookmarkedByCurrentUser = await _context.Bookmarks
                .AnyAsync(b => b.PostId == post.Id && b.UserId == currentUserId.Value);

            // ✅ Check repost status: user đã repost bài này chưa?
            dto.IsRepostedByCurrentUser = await _repostService.HasRepostedAsync(post.Id, currentUserId.Value);
        }

        // Lý do kiểm duyệt chỉ có ý nghĩa với chính tác giả, và chỉ khi bài chưa được duyệt.
        // Bài Approved thì không cần query — tránh N+1 trong các list lớn (feed, my-posts).
        if (post.UserId == currentUserId && post.ModerationStatus != ModerationStatus.Approved)
        {
            var moderation = await _context.ModerationResults
                .FirstOrDefaultAsync(m => m.TargetId == post.Id && m.TargetType == ModerationTargetType.Post);

            // Ưu tiên lý do từ admin; nếu không có thì dùng lý do do AI sinh.
            dto.ModerationReason = moderation?.AdminNote ?? moderation?.AuthorReason;

            // Id bản ghi kiểm duyệt để tác giả có thể gửi khiếu nại.
            dto.ModerationResultId = moderation?.Id;
        }

        if (post.OriginalPost != null && (post.OriginalPost.UserId == currentUserId || post.OriginalPost.ModerationStatus == ModerationStatus.Approved))
        {
            dto.OriginalPost = await MapToDto(post.OriginalPost, currentUserId, context);
        }

        return dto;
    }
    public async Task<LikeResponse> LikePostAsync(Guid postId, Guid userId)
    {
        // Check if post exists
        var post = await _context.Posts.FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted && (p.UserId == userId || p.ModerationStatus == ModerationStatus.Approved));

        if (post == null)
            throw new KeyNotFoundException("Post not found");

        // Check if already liked
        var existingLike = await _context.Likes
            .FirstOrDefaultAsync(l => l.PostId == postId && l.UserId == userId);

        if (existingLike != null)
            throw new InvalidOperationException("Post already liked");

        // Create like
        var like = new Like
        {
            Id = Guid.NewGuid(),
            PostId = postId,
            UserId = userId,
            CreatedAt = DateTime.UtcNow
        };

        _context.Likes.Add(like);

        // Increment likes count
        post.LikesCount++;
        post.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        _logger.LogInformation("User {UserId} liked post {PostId}", userId, postId);

        var likerProfile = await _userProfileRpcClient.GetProfileAsync(userId);
        var likerName = likerProfile.Found ? likerProfile.DisplayName : "Someone";

        try
        {
            await _postLikedPublisher.PublishAsync(new PostLikedEvent(
                post.UserId,
                userId,
                likerName,
                postId));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish PostLikedevent for post {PostId}", postId);
        }

        return new LikeResponse
        {
            LikeId = like.Id,
            PostId = postId,
            UserId = userId,
            TotalLikes = post.LikesCount,
            CreatedAt = like.CreatedAt
        };
    }

    public async Task UnlikePostAsync(Guid postId, Guid userId)
    {
        // Find the like
        var like = await _context.Likes
            .FirstOrDefaultAsync(l => l.PostId == postId && l.UserId == userId);

        if (like == null)
            throw new KeyNotFoundException("Like not found");

        // Get post to decrement count
        var post = await _context.Posts.FirstOrDefaultAsync(p => p.Id == postId);

        if (post == null)
            throw new KeyNotFoundException("Post not found");

        // Remove like
        _context.Likes.Remove(like);

        // Decrement likes count
        if (post.LikesCount > 0)
        {
            post.LikesCount--;
            post.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        _logger.LogInformation("User {UserId} unliked post {PostId}", userId, postId);
    }

    public async Task<List<LikeDto>> GetPostLikesAsync(Guid postId, Guid? currentUserId = null, int skip = 0, int take = 50)
    {
        // Check if post exists
        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId && !p.IsDeleted && (p.UserId == currentUserId || p.ModerationStatus == ModerationStatus.Approved));

        if (!postExists)
            throw new KeyNotFoundException("Post not found");

        var likes = await _context.Likes
            .Where(l => l.PostId == postId)
            .OrderByDescending(l => l.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        var userIds = likes.Select(l => l.UserId).Distinct().ToList();

        var profileResults = await Task.WhenAll(
            userIds.Select(id => _userProfileRpcClient.GetProfileAsync(id)));

        var profileLookup = userIds
            .Zip(profileResults, (id, profile) => new { id, profile })
            .ToDictionary(x => x.id, x => x.profile);

        return likes.Select(l =>
        {
            profileLookup.TryGetValue(l.UserId, out var profile);
            var displayName = profile?.Found == true ? profile.DisplayName : "Someone";

            return new LikeDto
            {
                LikeId = l.Id,
                PostId = l.PostId,
                UserId = l.UserId,
                DisplayName = displayName,
                AvatarUrl = profile?.Found == true ? profile.AvatarUrl ?? "" : "",
                CreatedAt = l.CreatedAt
            };
        }).ToList();
    }

    public async Task<List<PostReportDto>> GetPostReportsAsync(int skip = 0, int take = 20, ReportStatus? status = null)
    {
        var query = _context.PostReports
            .Include(r => r.Post)
            .ThenInclude(p => p.Media)
            .AsQueryable();
        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        var reportEntities = await query
            .OrderByDescending(r => r.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        var reporterIds = reportEntities
        .Select(r => r.ReporterId)
        .Distinct()
        .ToList();

        var profileResults = await Task.WhenAll(
            reporterIds.Select(id => _userProfileRpcClient.GetProfileAsync(id)));

        var profileLookup = reporterIds
           .Zip(profileResults, (id, profile) => new { id, profile })
           .ToDictionary(x => x.id, x => x.profile);

        return reportEntities
            .Select(r =>
            {
                profileLookup.TryGetValue(r.ReporterId, out var profile);
                var displayName = profile?.Found == true ? profile.DisplayName : "Someone";

                return new PostReportDto
                {
                    Id = r.Id,
                    PostId = r.PostId,
                    PostContent = r.Post?.Content ?? string.Empty,
                    PostMediaUrls = r.Post?.Media.Select(m => m.Url).ToList() ?? new List<string>(),
                    ReporterId = r.ReporterId,
                    ReporterDisplayName = displayName,
                    ReporterProfile = profile?.Found == true ? profile : null,
                    Reason = r.Reason,
                    AdditionalDetails = r.AdditionalDetails,
                    Status = r.Status,
                    AdminNote = r.AdminNote,
                    CreatedAt = r.CreatedAt,
                    ResolvedAt = r.ResolvedAt
                };
            })
            .ToList();
    }
    public async Task<PostReportDto> CreatePostReportAsync(Guid userId, ReportPostRequest request)
    {
        // Check if post exists
        var post = await _context.Posts
            .FirstOrDefaultAsync(p => p.Id == request.PostId && !p.IsDeleted);
        if (post == null)
            throw new KeyNotFoundException("Post not found");

        var existingReport = await _context.PostReports
            .FirstOrDefaultAsync(r => r.PostId == request.PostId && r.ReporterId == userId && r.Status == ReportStatus.Pending);
        if (existingReport != null)
            throw new InvalidOperationException("You have already reported this post and it's still pending review");

        var report = new PostReport
        {
            Id = Guid.NewGuid(),
            PostId = request.PostId,
            ReporterId = userId,
            Reason = request.Reason,
            AdditionalDetails = request.AdditionalDetails,
            Status = ReportStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

        _context.PostReports.Add(report);

        // Auto-hide post if it has 3 or more pending reports
        var pendingReportCount = await _context.PostReports
            .CountAsync(r => r.PostId == request.PostId && r.Status == ReportStatus.Pending);

        if (pendingReportCount >= 2) // After adding this report, count will be >= 3
        {
            post.Visibility = PostVisibility.Hidden;
            post.UpdatedAt = DateTime.UtcNow;
            _logger.LogInformation("Auto-hiding post {PostId} due to {Count} pending reports", request.PostId, pendingReportCount + 1);
        }

        await _context.SaveChangesAsync();

        // Liên kết report ↔ hàng đợi kiểm duyệt (Phase 3.6):
        // đủ ngưỡng report → tự đẩy bài vào hàng đợi kiểm duyệt lại,
        // đồng thời tăng điểm ưu tiên để admin xét trước.
        await _moderationReportService.HandleReportAsync(
            request.PostId,
            ModerationTargetType.Post);

        var reporterProfileResult = await _userProfileRpcClient.GetProfileAsync(userId);
        var reporterDisplayName = reporterProfileResult.Found ? reporterProfileResult.DisplayName : "Someone";

        // Reload post with media for DTO
        post = await _context.Posts
            .Include(p => p.Media)
            .FirstOrDefaultAsync(p => p.Id == request.PostId);

        return new PostReportDto
        {
            Id = report.Id,
            PostId = report.PostId,
            PostContent = post?.Content ?? string.Empty,
            PostMediaUrls = post?.Media.Select(m => m.Url).ToList() ?? new List<string>(),
            ReporterId = report.ReporterId,
            ReporterDisplayName = reporterDisplayName,
            ReporterProfile = reporterProfileResult.Found ? reporterProfileResult : null,
            Reason = report.Reason,
            AdditionalDetails = report.AdditionalDetails,
            Status = report.Status,
            CreatedAt = report.CreatedAt
        };
    }

    public async Task<PostReportDto> ResolvePostReportAsync(Guid reportId, string? adminNote = null)
    {
        var report = await _context.PostReports
            .Include(r => r.Post)
            .ThenInclude(p => p.Media)
            .FirstOrDefaultAsync(r => r.Id == reportId);

        if (report == null)
            throw new KeyNotFoundException("Report not found");

        if (report.Status != ReportStatus.Pending)
            throw new InvalidOperationException("Report has already been processed");

        report.Status = ReportStatus.Resolved;
        report.AdminNote = adminNote;
        report.ResolvedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        _logger.LogInformation("Post report {ReportId} resolved by admin", reportId);

        // Get reporter display name
        var reporterProfileResult = await _userProfileRpcClient.GetProfileAsync(report.ReporterId);
        var reporterDisplayName = reporterProfileResult.Found ? reporterProfileResult.DisplayName : "Someone";

        return new PostReportDto
        {
            Id = report.Id,
            PostId = report.PostId,
            PostContent = report.Post?.Content ?? string.Empty,
            PostMediaUrls = report.Post?.Media.Select(m => m.Url).ToList() ?? new List<string>(),
            ReporterId = report.ReporterId,
            ReporterDisplayName = reporterDisplayName,
            ReporterProfile = reporterProfileResult.Found ? reporterProfileResult : null,
            Reason = report.Reason,
            AdditionalDetails = report.AdditionalDetails,
            Status = report.Status,
            AdminNote = report.AdminNote,
            CreatedAt = report.CreatedAt,
            ResolvedAt = report.ResolvedAt
        };
    }

    public async Task<PostReportDto> DismissPostReportAsync(Guid reportId, string? adminNote = null)
    {
        var report = await _context.PostReports
            .Include(r => r.Post)
            .ThenInclude(p => p.Media)
            .FirstOrDefaultAsync(r => r.Id == reportId);

        if (report == null)
            throw new KeyNotFoundException("Report not found");

        if (report.Status != ReportStatus.Pending)
            throw new InvalidOperationException("Report has already been processed");

        report.Status = ReportStatus.Dismissed;
        report.AdminNote = adminNote;
        report.ResolvedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        _logger.LogInformation("Post report {ReportId} dismissed by admin", reportId);

        // Get reporter display name
        var reporterProfileResult = await _userProfileRpcClient.GetProfileAsync(report.ReporterId);
        var reporterDisplayName = reporterProfileResult.Found ? reporterProfileResult.DisplayName : "Someone";

        return new PostReportDto
        {
            Id = report.Id,
            PostId = report.PostId,
            PostContent = report.Post?.Content ?? string.Empty,
            PostMediaUrls = report.Post?.Media.Select(m => m.Url).ToList() ?? new List<string>(),
            ReporterId = report.ReporterId,
            ReporterDisplayName = reporterDisplayName,
            ReporterProfile = reporterProfileResult.Found ? reporterProfileResult : null,
            Reason = report.Reason,
            AdditionalDetails = report.AdditionalDetails,
            Status = report.Status,
            AdminNote = report.AdminNote,
            CreatedAt = report.CreatedAt,
            ResolvedAt = report.ResolvedAt
        };
    }

    public async Task<PostDto> ChangePostVisibilityAsync(Guid postId, Guid userId, PostVisibility postVisibility)
    {
        var post = await _context.Posts.FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);
        if (post == null)
            throw new KeyNotFoundException("Post not found");

        if (post.UserId != userId && postVisibility != PostVisibility.Hidden)
            throw new UnauthorizedAccessException("You can only change visibility of your own posts");

        post.Visibility = postVisibility;
        post.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        _logger.LogInformation("Changed visibility of post {PostId} to {Visibility}", postId, postVisibility);
        return await GetPostByIdAsync(postId, userId);
    }
}

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PostService.Configurations;
using PostService.DTOs;
using PostService.Enums;
using PostService.Messaging.Interface;
using PostService.Models;
using PostService.ServiceLayer.Implementation;
using PostService.ServiceLayer.Interface;

namespace Test.PostService.Feed;

public class ForYouFeedTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly PostDbContext _context;
    private readonly Mock<IUserFollowRpcClient> _follow = new();
    private readonly Mock<IForYouCandidatesRpcClient> _candidates = new();
    private readonly Mock<IUserProfileRpcClient> _profiles = new();
    private readonly Mock<IUserBlockRpcClient> _block = new();
    private readonly ForYouOptions _options = new();
    private readonly global::PostService.ServiceLayer.Implementation.PostService _postService;
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly InMemorySnapshotStore _snapshots = new();

    public ForYouFeedTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _context = new PostDbContext(new DbContextOptionsBuilder<PostDbContext>().UseSqlite(_connection).Options);
        _context.Database.EnsureCreated();

        _follow.Setup(f => f.GetFollowingIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _block.Setup(b => b.GetBlockRelatedUserIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _candidates.Setup(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<Guid, double>?)null);

        _postService = new global::PostService.ServiceLayer.Implementation.PostService(
            _context,
            Mock.Of<ICloudinaryService>(),
            _follow.Object,
            NullLogger<global::PostService.ServiceLayer.Implementation.PostService>.Instance,
            Mock.Of<IPostLikedPublisher>(),
            _profiles.Object,
            Mock.Of<IRepostService>(),
            Mock.Of<IPostMentionedPublisher>(),
            Mock.Of<IModerationEnqueuer>(),
            Mock.Of<IModerationReportService>(),
            _block.Object,
            _snapshots,
            CreateRankingService());
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task GetForYouFeedAsync_ExcludesOwnPendingDeletedHiddenAndOldPosts()
    {
        var visible = await SeedAsync();
        await SeedAsync(userId: _viewer);
        await SeedAsync(status: ModerationStatus.Pending);
        await SeedAsync(status: ModerationStatus.Rejected);
        await SeedAsync(isDeleted: true);
        await SeedAsync(visibility: PostVisibility.Hidden);
        await SeedAsync(visibility: PostVisibility.Private);
        await SeedAsync(type: PostType.Repost);
        await SeedAsync(ageHours: 24 * 31);

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([visible.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_ExcludesBlockRelatedUsers()
    {
        var blockedUser = Guid.NewGuid();
        _block.Setup(b => b.GetBlockRelatedUserIdsAsync(_viewer, It.IsAny<CancellationToken>())).ReturnsAsync([blockedUser]);
        var visible = await SeedAsync();
        await SeedAsync(userId: blockedUser);

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([visible.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_WhenBlockRpcFails_StillReturnsPosts()
    {
        _block.Setup(b => b.GetBlockRelatedUserIdsAsync(_viewer, It.IsAny<CancellationToken>())).ReturnsAsync((List<Guid>?)null);
        var visible = await SeedAsync();

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([visible.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_ShowsFollowersOnlyPostsOnlyFromFollowedUsers()
    {
        var followed = Guid.NewGuid();
        _follow.Setup(f => f.GetFollowingIdsAsync(_viewer, It.IsAny<CancellationToken>())).ReturnsAsync([followed]);
        var fromFollowed = await SeedAsync(userId: followed, visibility: PostVisibility.Followers);
        await SeedAsync(visibility: PostVisibility.Followers);

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([fromFollowed.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_RanksEngagedFreshPostsFirstAndPages()
    {
        var oldPopular = await SeedAsync(ageHours: 24 * 5, likes: 30);
        var freshActive = await SeedAsync(ageHours: 1, likes: 10, comments: 3);
        var freshQuiet = await SeedAsync(ageHours: 2);

        var all = await _postService.GetForYouFeedAsync(_viewer, 0, 10);
        var secondPage = await _postService.GetForYouFeedAsync(_viewer, 1, 1);

        Assert.Equal([freshActive.Id, freshQuiet.Id, oldPopular.Id], all.Select(p => p.Id));
        Assert.Equal([freshQuiet.Id], secondPage.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_WithAsOf_KeepsPagesStableWhenRankingChanges()
    {
        var asOf = DateTime.UtcNow;
        var first = await SeedAsync(ageHours: 1, likes: 10);
        var second = await SeedAsync(ageHours: 1, likes: 5);
        var third = await SeedAsync(ageHours: 1);

        var page1 = await _postService.GetForYouFeedAsync(_viewer, 0, 1, asOf);

        await SeedAsync(ageHours: 0, likes: 100);
        var boosted = await _context.Posts.SingleAsync(p => p.Id == third.Id);
        boosted.LikesCount = 50;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var page2 = await _postService.GetForYouFeedAsync(_viewer, 1, 1, asOf);
        var page3 = await _postService.GetForYouFeedAsync(_viewer, 2, 1, asOf);

        Assert.Equal([first.Id], page1.Select(p => p.Id));
        Assert.Equal([second.Id], page2.Select(p => p.Id));
        Assert.Equal([third.Id], page3.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_WithAsOf_DropsPostsDeletedAfterSnapshot()
    {
        var asOf = DateTime.UtcNow;
        var kept = await SeedAsync(likes: 5);
        var removed = await SeedAsync();
        await _postService.GetForYouFeedAsync(_viewer, 0, 1, asOf);

        var deleted = await _context.Posts.SingleAsync(p => p.Id == removed.Id);
        deleted.IsDeleted = true;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var result = await _postService.GetForYouFeedAsync(_viewer, 0, 10, asOf);

        Assert.Equal([kept.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_BoostsAuthorsTheViewerEngagesWith()
    {
        var favorite = Guid.NewGuid();
        var olderFromFavorite = await SeedAsync(userId: favorite, ageHours: 24 * 40);
        await SeedLikeAsync(olderFromFavorite.Id, ageHours: 24);
        await SeedCommentAsync(olderFromFavorite.Id, ageHours: 24);
        var fromFavorite = await SeedAsync(userId: favorite, ageHours: 3, likes: 2);
        var fromStranger = await SeedAsync(ageHours: 3, likes: 3);

        var personalized = await _postService.GetForYouFeedAsync(_viewer);
        _options.PersonalizationEnabled = false;
        var unpersonalized = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([fromFavorite.Id, fromStranger.Id], personalized.Select(p => p.Id));
        Assert.Equal([fromStranger.Id, fromFavorite.Id], unpersonalized.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_BoostsHashtagsTheViewerSaved()
    {
        var exam = await SeedHashtagAsync("lichthi");
        var saved = await SeedAsync(ageHours: 24 * 40);
        await TagAsync(saved.Id, exam.Id);
        await SeedBookmarkAsync(saved.Id, ageHours: 48);
        var tagged = await SeedAsync(ageHours: 3, likes: 2);
        await TagAsync(tagged.Id, exam.Id);
        var untagged = await SeedAsync(ageHours: 3, likes: 3);

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([tagged.Id, untagged.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_BoostsFollowedAuthors()
    {
        var followed = Guid.NewGuid();
        _follow.Setup(f => f.GetFollowingIdsAsync(_viewer, It.IsAny<CancellationToken>())).ReturnsAsync([followed]);
        var fromFollowed = await SeedAsync(userId: followed, ageHours: 3, likes: 2);
        var fromStranger = await SeedAsync(ageHours: 3, likes: 3);

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([fromFollowed.Id, fromStranger.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_BoostsPostsSimilarToWhatTheViewerLiked()
    {
        var liked = await SeedAsync(ageHours: 24 * 40);
        await SeedLikeAsync(liked.Id, ageHours: 24);
        var similar = await SeedAsync(ageHours: 3, likes: 2);
        var unrelated = await SeedAsync(ageHours: 3, likes: 3);
        ForYouCandidatesRpcRequest? sent = null;
        _candidates.Setup(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ForYouCandidatesRpcRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(new Dictionary<Guid, double> { [similar.Id] = 0.8 });

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([similar.Id, unrelated.Id], result.Select(p => p.Id));
        Assert.NotNull(sent);
        Assert.Equal([liked.Id], sent.Seeds.Select(s => s.PostId));
        Assert.Equal(_viewer, sent.UserId);
    }

    [Fact]
    public async Task RankAsync_AddsSimilarPostsBeyondTheRecentCandidateWindow()
    {
        var liked = await SeedAsync(ageHours: 24 * 40);
        await SeedLikeAsync(liked.Id, ageHours: 24);
        var older = await SeedAsync(ageHours: 24 * 20);
        var deletedSimilar = await SeedAsync(ageHours: 24 * 20, isDeleted: true);
        var recent = Enumerable.Range(0, ForYouRanker.CandidateLimit).Select(i => NewPost(Guid.NewGuid(), ageHours: 1 + i * 0.01)).ToList();
        _context.Posts.AddRange(recent);
        await SaveAsync();
        _candidates.Setup(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, double> { [older.Id] = 0.7, [deletedSimilar.Id] = 0.9 });

        var ranked = await CreateRankingService().RankAsync(_viewer, [], DateTime.UtcNow);

        Assert.Contains(older.Id, ranked);
        Assert.DoesNotContain(deletedSimilar.Id, ranked);
        Assert.Equal(ForYouRanker.CandidateLimit + 1, ranked.Count);
    }

    [Fact]
    public async Task GetForYouFeedAsync_WithoutInteractions_SkipsSimilarityRpc()
    {
        await SeedAsync();

        await _postService.GetForYouFeedAsync(_viewer);

        _candidates.Verify(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetForYouFeedAsync_AttachesAuthorsWithFollowFlagFromOneBatchCall()
    {
        var followed = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        _follow.Setup(f => f.GetFollowingIdsAsync(_viewer, It.IsAny<CancellationToken>())).ReturnsAsync([followed]);
        await SeedAsync(userId: followed, likes: 5);
        await SeedAsync(userId: stranger);
        IReadOnlyCollection<Guid>? requested = null;
        _profiles.Setup(p => p.GetProfilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<Guid>, CancellationToken>((ids, _) => requested = ids)
            .ReturnsAsync(new Dictionary<Guid, UserProfileSummaryDto>
            {
                [followed] = new() { UserId = followed, DisplayName = "an", AvatarUrl = "a.png" },
                [stranger] = new() { UserId = stranger, DisplayName = "binh" }
            });

        var result = await _postService.GetForYouFeedAsync(_viewer);

        var byAuthor = result.ToDictionary(p => p.UserId);
        Assert.Equal("an", byAuthor[followed].Author!.DisplayName);
        Assert.Equal("a.png", byAuthor[followed].Author!.AvatarUrl);
        Assert.True(byAuthor[followed].Author!.IsFollowedByCurrentUser);
        Assert.False(byAuthor[stranger].Author!.IsFollowedByCurrentUser);
        Assert.Equal(new[] { followed, stranger }.OrderBy(x => x), requested!.OrderBy(x => x));
        _profiles.Verify(p => p.GetProfilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetForYouFeedAsync_WhenProfileBatchFails_ReturnsPostsWithoutAuthor()
    {
        _profiles.Setup(p => p.GetProfilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<Guid, UserProfileSummaryDto>?)null);
        var visible = await SeedAsync();

        var result = await _postService.GetForYouFeedAsync(_viewer);

        var post = Assert.Single(result);
        Assert.Equal(visible.Id, post.Id);
        Assert.Null(post.Author);
    }

    [Fact]
    public async Task GetForYouFeedAsync_SetsViewerStatusFlagsPerPost()
    {
        var liked = await SeedAsync(likes: 3);
        var bookmarked = await SeedAsync(likes: 2);
        var reposted = await SeedAsync(likes: 1);
        var untouched = await SeedAsync();
        await SeedLikeAsync(liked.Id, ageHours: 1);
        await SeedBookmarkAsync(bookmarked.Id, ageHours: 1);
        var repost = NewPost(_viewer, ageHours: 1, type: PostType.Repost);
        repost.OriginalPostId = reposted.Id;
        _context.Posts.Add(repost);
        await SaveAsync();

        var result = (await _postService.GetForYouFeedAsync(_viewer)).ToDictionary(p => p.Id);

        Assert.True(result[liked.Id].IsLikedByCurrentUser);
        Assert.False(result[liked.Id].IsBookmarkedByCurrentUser);
        Assert.True(result[bookmarked.Id].IsBookmarkedByCurrentUser);
        Assert.True(result[reposted.Id].IsRepostedByCurrentUser);
        Assert.False(result[untouched.Id].IsLikedByCurrentUser || result[untouched.Id].IsBookmarkedByCurrentUser || result[untouched.Id].IsRepostedByCurrentUser);
    }

    [Fact]
    public async Task GetUserPostsAsync_WithoutFollowList_LeavesAuthorEmpty()
    {
        var author = Guid.NewGuid();
        var post = await SeedAsync(userId: author);
        await SeedLikeAsync(post.Id, ageHours: 1);

        var result = await _postService.GetUserPostsAsync(author, _viewer);

        var dto = Assert.Single(result);
        Assert.True(dto.IsLikedByCurrentUser);
        Assert.Null(dto.Author);
        _profiles.Verify(p => p.GetProfilesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Personalize_WithEmptyProfileAndNoFollow_KeepsBaseScore()
    {
        var score = ForYouRanker.Personalize(0.42, Guid.NewGuid(), [Guid.NewGuid()], false, 0, ForYouProfile.Empty, new ForYouOptions());

        Assert.Equal(0.42, score);
    }

    [Fact]
    public void InteractionDecay_HalvesEveryHalfLife()
    {
        var now = DateTime.UtcNow;

        Assert.Equal(1.0, ForYouRanker.InteractionDecay(now, now));
        Assert.Equal(0.5, ForYouRanker.InteractionDecay(now.AddDays(-14), now), 6);
    }

    [Fact]
    public void Diversify_CapsPostsPerAuthorOnEachPage()
    {
        var hot = Guid.NewGuid();
        var other = Guid.NewGuid();
        var hotPosts = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
        var otherPost = Guid.NewGuid();
        var order = hotPosts.Append(otherPost).ToList();
        var authors = hotPosts.ToDictionary(id => id, _ => hot);
        authors[otherPost] = other;

        var result = ForYouRanker.Diversify(order, order, authors);

        Assert.Equal([hotPosts[0], hotPosts[1], otherPost, hotPosts[2]], result);
    }

    [Fact]
    public void Diversify_FillsEveryFourthSlotFromExplorationOrder()
    {
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        var authors = ids.ToDictionary(id => id, _ => Guid.NewGuid());
        var exploration = new List<Guid> { ids[4], ids[0], ids[1], ids[2], ids[3] };

        var result = ForYouRanker.Diversify(ids, exploration, authors);

        Assert.Equal([ids[0], ids[1], ids[2], ids[4], ids[3]], result);
    }

    [Fact]
    public void Score_DecaysWithAgeAndGrowsWithEngagement()
    {
        var now = DateTime.UtcNow;

        Assert.True(ForYouRanker.Score(5, 0, now.AddHours(-1), now) > ForYouRanker.Score(5, 0, now.AddHours(-10), now));
        Assert.True(ForYouRanker.Score(5, 2, now.AddHours(-3), now) > ForYouRanker.Score(5, 0, now.AddHours(-3), now));
        Assert.True(ForYouRanker.Score(0, 1, now, now) > ForYouRanker.Score(1, 0, now, now));
    }

    [Fact]
    public async Task GetForYouFeedAsync_StrongInterestOutranksAFewDaysOfAge()
    {
        var fees = await SeedHashtagAsync("hocphi");
        for (var i = 0; i < 3; i++)
        {
            var saved = await SeedAsync(ageHours: 24 * 40);
            await TagAsync(saved.Id, fees.Id);
            await SeedBookmarkAsync(saved.Id, ageHours: 24);
        }
        var olderOnTopic = await SeedAsync(ageHours: 24 * 5, likes: 2);
        await TagAsync(olderOnTopic.Id, fees.Id);
        var fresherOffTopic = await SeedAsync(ageHours: 24, likes: 2);
        _candidates.Setup(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, double> { [olderOnTopic.Id] = 0.8 });

        var result = await _postService.GetForYouFeedAsync(_viewer);

        Assert.Equal([olderOnTopic.Id, fresherOffTopic.Id], result.Select(p => p.Id));
    }

    [Fact]
    public async Task GetForYouFeedAsync_SendsPostsTheViewerDwelledOnAsSemanticSeeds()
    {
        var read = await SeedAsync(ageHours: 24 * 40);
        var skimmed = await SeedAsync(ageHours: 24 * 40);
        await RecordViewsAsync((read.Id, 20_000), (skimmed.Id, 1_000));
        ForYouCandidatesRpcRequest? sent = null;
        _candidates.Setup(c => c.GetCandidatesAsync(It.IsAny<ForYouCandidatesRpcRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ForYouCandidatesRpcRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync((IReadOnlyDictionary<Guid, double>?)null);

        await _postService.GetForYouFeedAsync(_viewer);

        Assert.NotNull(sent);
        var seed = Assert.Single(sent.Seeds);
        Assert.Equal(read.Id, seed.PostId);
        Assert.InRange(seed.Weight, 0.6, ForYouRanker.MaxDwellWeight);
    }

    [Fact]
    public async Task RecordViewsAsync_AccumulatesCappedDwellAndSkipsOwnAndDeletedPosts()
    {
        var post = await SeedAsync();
        var own = await SeedAsync(userId: _viewer);
        var deleted = await SeedAsync(isDeleted: true);

        await RecordViewsAsync((post.Id, 10_000), (post.Id, 90_000), (own.Id, 5_000), (deleted.Id, 5_000));
        await RecordViewsAsync((post.Id, 5_000));

        var view = Assert.Single(await _context.PostViews.ToListAsync());
        Assert.Equal(post.Id, view.PostId);
        Assert.Equal(10_000 + PostViewService.MaxDwellMsPerView + 5_000, view.DwellMs);

        for (var i = 0; i < 10; i++)
            await RecordViewsAsync((post.Id, PostViewService.MaxDwellMsPerView));
        Assert.Equal(PostViewService.MaxTotalDwellMs, (await _context.PostViews.SingleAsync()).DwellMs);
    }

    [Fact]
    public async Task RecordViewsAsync_RejectsOversizedBatches()
    {
        var views = Enumerable.Range(0, PostViewService.MaxViewsPerRequest + 1)
            .Select(_ => new PostViewEntry { PostId = Guid.NewGuid(), DwellMs = 5_000 })
            .ToList();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new PostViewService(_context, NullLogger<PostViewService>.Instance).RecordViewsAsync(_viewer, views));
    }

    private async Task RecordViewsAsync(params (Guid PostId, int DwellMs)[] views)
    {
        await new PostViewService(_context, NullLogger<PostViewService>.Instance)
            .RecordViewsAsync(_viewer, views.Select(v => new PostViewEntry { PostId = v.PostId, DwellMs = v.DwellMs }).ToList());
        _context.ChangeTracker.Clear();
    }

    private async Task<Post> SeedAsync(
        Guid? userId = null,
        ModerationStatus status = ModerationStatus.Approved,
        PostVisibility visibility = PostVisibility.Public,
        PostType type = PostType.Original,
        bool isDeleted = false,
        double ageHours = 3,
        int likes = 0,
        int comments = 0)
    {
        var post = NewPost(userId ?? Guid.NewGuid(), ageHours, status, visibility, type, isDeleted, likes, comments);
        _context.Posts.Add(post);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return post;
    }

    private static Post NewPost(
        Guid userId,
        double ageHours,
        ModerationStatus status = ModerationStatus.Approved,
        PostVisibility visibility = PostVisibility.Public,
        PostType type = PostType.Original,
        bool isDeleted = false,
        int likes = 0,
        int comments = 0)
    {
        var createdAt = DateTime.UtcNow.AddHours(-ageHours);
        return new Post
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Content = "Bài test",
            ModerationStatus = status,
            Visibility = visibility,
            PostType = type,
            IsDeleted = isDeleted,
            LikesCount = likes,
            CommentsCount = comments,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
    }

    private ForYouRankingService CreateRankingService() =>
        new(_context, _follow.Object, _candidates.Object, new InterestProfileService(_context), Options.Create(_options));

    private async Task SeedLikeAsync(Guid postId, double ageHours)
    {
        _context.Likes.Add(new Like { Id = Guid.NewGuid(), PostId = postId, UserId = _viewer, CreatedAt = DateTime.UtcNow.AddHours(-ageHours) });
        await SaveAsync();
    }

    private async Task SeedCommentAsync(Guid postId, double ageHours)
    {
        var at = DateTime.UtcNow.AddHours(-ageHours);
        _context.Comments.Add(new Comment { Id = Guid.NewGuid(), PostId = postId, UserId = _viewer, Content = "hay", CreatedAt = at, UpdatedAt = at });
        await SaveAsync();
    }

    private async Task SeedBookmarkAsync(Guid postId, double ageHours)
    {
        _context.Bookmarks.Add(new Bookmark { Id = Guid.NewGuid(), PostId = postId, UserId = _viewer, CreatedAt = DateTime.UtcNow.AddHours(-ageHours) });
        await SaveAsync();
    }

    private async Task<Hashtag> SeedHashtagAsync(string name)
    {
        var hashtag = new Hashtag { Id = Guid.NewGuid(), Name = name, NormalizedName = name, CreatedAt = DateTime.UtcNow, LastUsedAt = DateTime.UtcNow };
        _context.Hashtags.Add(hashtag);
        await SaveAsync();
        return hashtag;
    }

    private async Task TagAsync(Guid postId, Guid hashtagId)
    {
        _context.PostHashtags.Add(new PostHashtag { PostId = postId, HashtagId = hashtagId, CreatedAt = DateTime.UtcNow });
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private sealed class InMemorySnapshotStore : IForYouSnapshotStore
    {
        private readonly Dictionary<(Guid, DateTime), List<Guid>> _store = [];

        public Task<List<Guid>?> GetAsync(Guid userId, DateTime snapshotAt) =>
            Task.FromResult(_store.TryGetValue((userId, snapshotAt), out var ids) ? ids : null);

        public Task SaveAsync(Guid userId, DateTime snapshotAt, List<Guid> rankedPostIds)
        {
            _store[(userId, snapshotAt)] = rankedPostIds;
            return Task.CompletedTask;
        }
    }
}

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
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
    private readonly Mock<IUserBlockRpcClient> _block = new();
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

        _postService = new global::PostService.ServiceLayer.Implementation.PostService(
            _context,
            Mock.Of<ICloudinaryService>(),
            _follow.Object,
            NullLogger<global::PostService.ServiceLayer.Implementation.PostService>.Instance,
            Mock.Of<IPostLikedPublisher>(),
            Mock.Of<IUserProfileRpcClient>(),
            Mock.Of<IRepostService>(),
            Mock.Of<IPostMentionedPublisher>(),
            Mock.Of<IModerationEnqueuer>(),
            Mock.Of<IModerationReportService>(),
            _block.Object,
            _snapshots);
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
    public void Score_DecaysWithAgeAndGrowsWithEngagement()
    {
        var now = DateTime.UtcNow;

        Assert.True(ForYouRanker.Score(5, 0, now.AddHours(-1), now) > ForYouRanker.Score(5, 0, now.AddHours(-10), now));
        Assert.True(ForYouRanker.Score(5, 2, now.AddHours(-3), now) > ForYouRanker.Score(5, 0, now.AddHours(-3), now));
        Assert.True(ForYouRanker.Score(0, 1, now, now) > ForYouRanker.Score(1, 0, now, now));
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
        var createdAt = DateTime.UtcNow.AddHours(-ageHours);
        var post = new Post
        {
            Id = Guid.NewGuid(),
            UserId = userId ?? Guid.NewGuid(),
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
        _context.Posts.Add(post);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return post;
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

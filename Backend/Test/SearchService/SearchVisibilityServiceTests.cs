using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Messaging.Interface;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class SearchVisibilityServiceTests
{
    private readonly Mock<IUserFollowRpcClient> _follow = new();
    private readonly Mock<IUserBlockRpcClient> _block = new();
    private readonly Mock<IRedisCache> _cache = new();
    private readonly SearchVisibilityService _service;

    public SearchVisibilityServiceTests()
    {
        _cache.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid[]?)null);

        _service = new SearchVisibilityService(
            _follow.Object, _block.Object, _cache.Object,
            NullLogger<SearchVisibilityService>.Instance);
    }

    [Fact]
    public async Task GetFilter_ReturnsFollowingAndBlockedIds()
    {
        var userId = Guid.NewGuid();
        var following = new[] { Guid.NewGuid() };
        var blocked = new[] { Guid.NewGuid(), Guid.NewGuid() };

        _follow.Setup(c => c.GetFollowingIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(following);
        _block.Setup(c => c.GetBlockedUserIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(blocked);

        var filter = await _service.GetFilterAsync(userId);

        Assert.Equal(userId, filter.ViewerId);
        Assert.Equal(following, filter.FollowingIds);
        Assert.Equal(blocked, filter.BlockedUserIds);
        Assert.False(filter.PublicOnly);
    }

    [Fact]
    public async Task GetFilter_UsesCachedLists_WithoutCallingRpc()
    {
        var userId = Guid.NewGuid();
        var cachedFollowing = new[] { Guid.NewGuid() };
        var cachedBlocked = new[] { Guid.NewGuid() };

        _cache.Setup(c => c.GetAsync($"search:following:{userId}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(cachedFollowing);
        _cache.Setup(c => c.GetAsync($"search:blocked:{userId}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(cachedBlocked);

        var filter = await _service.GetFilterAsync(userId);

        Assert.Equal(cachedFollowing, filter.FollowingIds);
        Assert.Equal(cachedBlocked, filter.BlockedUserIds);
        _follow.Verify(c => c.GetFollowingIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _block.Verify(c => c.GetBlockedUserIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetFilter_BlockRpcFails_FailsClosedToPublicOnly()
    {
        var userId = Guid.NewGuid();
        _follow.Setup(c => c.GetFollowingIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _block.Setup(c => c.GetBlockedUserIdsAsync(userId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("rabbit down"));

        var filter = await _service.GetFilterAsync(userId);

        Assert.True(filter.PublicOnly);
        Assert.Empty(filter.BlockedUserIds);
    }

    [Fact]
    public async Task GetFilter_BlockRpcReturnsNull_FailsClosedToPublicOnly()
    {
        var userId = Guid.NewGuid();
        _follow.Setup(c => c.GetFollowingIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _block.Setup(c => c.GetBlockedUserIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync((Guid[]?)null);

        var filter = await _service.GetFilterAsync(userId);

        Assert.True(filter.PublicOnly);
    }

    [Fact]
    public async Task GetFilter_CachesSuccessfulRpcResults()
    {
        var userId = Guid.NewGuid();
        var following = new[] { Guid.NewGuid() };
        var blocked = new[] { Guid.NewGuid() };

        _follow.Setup(c => c.GetFollowingIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(following);
        _block.Setup(c => c.GetBlockedUserIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(blocked);

        await _service.GetFilterAsync(userId);

        _cache.Verify(c => c.SetAsync($"search:following:{userId}", following, It.IsAny<CancellationToken>()), Times.Once);
        _cache.Verify(c => c.SetAsync($"search:blocked:{userId}", blocked, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetFilter_DoesNotCacheFailedBlockRpcResult()
    {
        var userId = Guid.NewGuid();
        _follow.Setup(c => c.GetFollowingIdsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _block.Setup(c => c.GetBlockedUserIdsAsync(userId, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await _service.GetFilterAsync(userId);

        _cache.Verify(c => c.SetAsync($"search:blocked:{userId}", It.IsAny<Guid[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

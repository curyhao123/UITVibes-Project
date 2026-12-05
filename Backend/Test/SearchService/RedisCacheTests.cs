using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using SearchService.Configurations;
using SearchService.ServiceLayer.Implementation;
using StackExchange.Redis;

namespace Test.SearchService;

public class RedisCacheTests
{
    private readonly Mock<IDatabase> _db = new();
    private readonly Mock<IConnectionMultiplexer> _redis = new();

    public RedisCacheTests()
    {
        _redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_db.Object);
    }

    private RedisCache CreateCache() => new(
        _redis.Object,
        Options.Create(new SearchOptions { FilterCacheMinutes = 5 }),
        NullLogger<RedisCache>.Instance);

    [Fact]
    public async Task GetAsync_Miss_ReturnsNull()
    {
        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisValue.Null);

        Assert.Null(await CreateCache().GetAsync("search:following:x"));
    }

    [Fact]
    public async Task GetAsync_ParsesGuidList()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync($"{a},{b}");

        var result = await CreateCache().GetAsync("search:following:x");

        Assert.NotNull(result);
        Assert.Equal(new[] { a, b }, result);
    }

    [Fact]
    public async Task GetAsync_EmptyMarker_ReturnsEmptyArray()
    {
        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync("[]");

        var result = await CreateCache().GetAsync("search:blocked:x");

        Assert.NotNull(result);
        Assert.Empty(result!);
    }

    [Fact]
    public async Task SetAsync_EmptyList_StoresMarker()
    {
        RedisValue? stored = null;
        _db.Setup(d => d.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .Callback((RedisKey _, RedisValue value, TimeSpan? _, bool _, When _, CommandFlags _) => stored = value)
            .ReturnsAsync(true);

        await CreateCache().SetAsync("search:blocked:x", []);

        Assert.NotNull(stored);
        Assert.Equal("[]", stored!.Value.ToString());
    }

    [Fact]
    public async Task SetAsync_NonEmptyList_JoinsIds()
    {
        var id = Guid.NewGuid();
        RedisValue? stored = null;
        _db.Setup(d => d.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .Callback((RedisKey _, RedisValue value, TimeSpan? _, bool _, When _, CommandFlags _) => stored = value)
            .ReturnsAsync(true);

        await CreateCache().SetAsync("search:following:x", [id]);

        Assert.NotNull(stored);
        Assert.Equal(id.ToString(), stored!.Value.ToString());
    }

    [Fact]
    public async Task GetAsync_RedisThrows_ReturnsNullInsteadOfThrowing()
    {
        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"));

        Assert.Null(await CreateCache().GetAsync("search:following:x"));
    }
}

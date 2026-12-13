using PostService.ServiceLayer.Interface;
using StackExchange.Redis;

namespace PostService.ServiceLayer.Implementation;

/// <summary>
/// Keeps the ranked For You order of one scroll session so later pages slice the same list.
/// </summary>
public class RedisForYouSnapshotStore : IForYouSnapshotStore
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisForYouSnapshotStore> _logger;

    public RedisForYouSnapshotStore(IConnectionMultiplexer redis, ILogger<RedisForYouSnapshotStore> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<List<Guid>?> GetAsync(Guid userId, DateTime snapshotAt)
    {
        try
        {
            var value = await _redis.GetDatabase().StringGetAsync(Key(userId, snapshotAt));
            if (value.IsNullOrEmpty) return null;
            return ((string)value!).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read For You snapshot for user {UserId}", userId);
            return null;
        }
    }

    public async Task SaveAsync(Guid userId, DateTime snapshotAt, List<Guid> rankedPostIds)
    {
        try
        {
            await _redis.GetDatabase().StringSetAsync(Key(userId, snapshotAt), string.Join(',', rankedPostIds), Ttl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save For You snapshot for user {UserId}", userId);
        }
    }

    private static string Key(Guid userId, DateTime snapshotAt) => $"post:foryou:{userId}:{snapshotAt.Ticks}";
}

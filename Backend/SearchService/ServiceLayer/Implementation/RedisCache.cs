using Microsoft.Extensions.Options;
using SearchService.Configurations;
using SearchService.ServiceLayer.Interface;
using StackExchange.Redis;

namespace SearchService.ServiceLayer.Implementation;

public class RedisCache : IRedisCache
{
    // Marker cho danh sách rỗng — Redis không phân biệt chuỗi rỗng với key không tồn tại.
    private const string EmptyMarker = "[]";

    private readonly IConnectionMultiplexer _redis;
    private readonly SearchOptions _options;
    private readonly ILogger<RedisCache> _logger;

    public RedisCache(
        IConnectionMultiplexer redis,
        IOptions<SearchOptions> options,
        ILogger<RedisCache> logger)
    {
        _redis = redis;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<Guid[]?> GetAsync(string key, CancellationToken ct = default)
    {
        var raw = await GetStringAsync(key, ct);
        if (raw is null) return null;
        if (raw == EmptyMarker) return [];

        return raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Guid.TryParse(part, out var parsed) ? parsed : (Guid?)null)
            .Where(parsed => parsed.HasValue)
            .Select(parsed => parsed!.Value)
            .ToArray();
    }

    public async Task SetAsync(string key, Guid[] value, CancellationToken ct = default) =>
        await SetStringAsync(
            key,
            value.Length == 0 ? EmptyMarker : string.Join(',', value),
            TimeSpan.FromMinutes(_options.FilterCacheMinutes),
            ct);

    public async Task<string?> GetStringAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var db = _redis.GetDatabase();
            var value = await db.StringGetAsync(key);
            return value.IsNullOrEmpty ? null : value.ToString();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Redis chết không được làm hỏng tìm kiếm → coi như cache miss.
            _logger.LogWarning(ex, "Redis read failed for key {Key}", key);
            return null;
        }
    }

    public async Task SetStringAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
    {
        try
        {
            var db = _redis.GetDatabase();
            await db.StringSetAsync(key, value, ttl);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Redis write failed for key {Key}", key);
        }
    }
}

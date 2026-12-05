using SearchService.DTOs;
using SearchService.Messaging.Interface;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public class SearchVisibilityService : ISearchVisibilityService
{
    private const string FollowingCacheKeyPrefix = "search:following:";
    private const string BlockedCacheKeyPrefix = "search:blocked:";

    private readonly IUserFollowRpcClient _followRpcClient;
    private readonly IUserBlockRpcClient _blockRpcClient;
    private readonly IRedisCache _cache;
    private readonly ILogger<SearchVisibilityService> _logger;

    public SearchVisibilityService(
        IUserFollowRpcClient followRpcClient,
        IUserBlockRpcClient blockRpcClient,
        IRedisCache cache,
        ILogger<SearchVisibilityService> logger)
    {
        _followRpcClient = followRpcClient;
        _blockRpcClient = blockRpcClient;
        _cache = cache;
        _logger = logger;
    }

    public async Task<VisibilityFilter> GetFilterAsync(Guid userId, CancellationToken ct = default)
    {
        var followingTask = ResolveAsync(
            $"{FollowingCacheKeyPrefix}{userId}",
            () => _followRpcClient.GetFollowingIdsAsync(userId, ct),
            "following",
            userId,
            ct);

        var blockedTask = ResolveAsync(
            $"{BlockedCacheKeyPrefix}{userId}",
            () => _blockRpcClient.GetBlockedUserIdsAsync(userId, ct),
            "block",
            userId,
            ct);

        await Task.WhenAll(followingTask, blockedTask);

        var following = await followingTask;
        var blocked = await blockedTask;

        // Block list không lấy được → không dám hiển thị nội dung "Followers" vì có thể
        // thuộc người bị chặn. Fail-closed: chỉ trả nội dung Public.
        var publicOnly = blocked.RpcFailed;

        return new VisibilityFilter(userId, following.Ids, blocked.Ids, publicOnly);
    }

    private async Task<(Guid[] Ids, bool RpcFailed)> ResolveAsync(
        string cacheKey,
        Func<Task<Guid[]?>> fetchAsync,
        string relationName,
        Guid userId,
        CancellationToken ct)
    {
        var cached = await _cache.GetAsync(cacheKey, ct);
        if (cached is not null)
            return (cached, false);

        Guid[]? ids;
        try
        {
            ids = await fetchAsync();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "RPC failed when fetching {Relation} list for user {UserId}", relationName, userId);
            return ([], true);
        }

        if (ids is null)
        {
            _logger.LogWarning("RPC returned no result when fetching {Relation} list for user {UserId}",
                relationName, userId);
            return ([], true);
        }

        await _cache.SetAsync(cacheKey, ids, ct);
        return (ids, false);
    }
}

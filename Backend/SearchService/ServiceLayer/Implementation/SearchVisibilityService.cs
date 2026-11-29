using SearchService.DTOs;
using SearchService.Messaging.Interface;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public class SearchVisibilityService : ISearchVisibilityService
{
    private readonly IUserFollowRpcClient _followRpcClient;
    private readonly IUserBlockRpcClient _blockRpcClient;
    private readonly ILogger<SearchVisibilityService> _logger;

    public SearchVisibilityService(
        IUserFollowRpcClient followRpcClient,
        IUserBlockRpcClient blockRpcClient,
        ILogger<SearchVisibilityService> logger)
    {
        _followRpcClient = followRpcClient;
        _blockRpcClient = blockRpcClient;
        _logger = logger;
    }

    public async Task<VisibilityFilter> GetFilterAsync(Guid userId, CancellationToken ct = default)
    {
        var followingTask = FetchSafeAsync(
            () => _followRpcClient.GetFollowingIdsAsync(userId, ct),
            "following",
            userId,
            ct);

        var blockedTask = FetchSafeAsync(
            () => _blockRpcClient.GetBlockedUserIdsAsync(userId, ct),
            "block",
            userId,
            ct);

        await Task.WhenAll(followingTask, blockedTask);

        return new VisibilityFilter(userId, await followingTask, await blockedTask);
    }

    private async Task<Guid[]> FetchSafeAsync(
        Func<Task<Guid[]?>> fetchAsync,
        string relationName,
        Guid userId,
        CancellationToken ct)
    {
        try
        {
            return await fetchAsync() ?? [];
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "RPC failed when fetching {Relation} list for user {UserId}", relationName, userId);
            return [];
        }
    }
}

using SearchService.DTOs;
using SearchService.Messaging.Interface;

namespace SearchService.Messaging.Implementation;

public class UserFollowRpcClient : IUserFollowRpcClient
{
    public const string QueueName = "user.follow.get";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly IRpcCaller _rpcCaller;

    public UserFollowRpcClient(IRpcCaller rpcCaller)
    {
        _rpcCaller = rpcCaller;
    }

    public async Task<Guid[]?> GetFollowingIdsAsync(Guid userId, CancellationToken ct = default)
    {
        var ids = await _rpcCaller.CallAsync<List<Guid>>(
            QueueName, new UserFollowRpcRequest { UserId = userId }, Timeout, ct);
        return ids?.ToArray();
    }
}

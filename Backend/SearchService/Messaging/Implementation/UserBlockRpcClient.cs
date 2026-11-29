using SearchService.DTOs;
using SearchService.Messaging.Interface;

namespace SearchService.Messaging.Implementation;

public class UserBlockRpcClient : IUserBlockRpcClient
{
    public const string QueueName = "user.block.list.get";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly IRpcCaller _rpcCaller;
    private readonly ILogger<UserBlockRpcClient> _logger;

    public UserBlockRpcClient(IRpcCaller rpcCaller, ILogger<UserBlockRpcClient> logger)
    {
        _rpcCaller = rpcCaller;
        _logger = logger;
    }

    public async Task<Guid[]?> GetBlockedUserIdsAsync(Guid userId, CancellationToken ct = default)
    {
        var response = await _rpcCaller.CallAsync<BlockListRpcResponse>(
            QueueName, new BlockListRpcRequest { UserId = userId }, Timeout, ct);

        if (response is null)
            return null;

        if (!response.IsSuccess)
        {
            _logger.LogWarning("UserService failed to load block list for user {UserId}", userId);
            return null;
        }

        return response.UserIds.ToArray();
    }
}

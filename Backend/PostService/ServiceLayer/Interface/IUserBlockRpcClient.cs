namespace PostService.ServiceLayer.Interface;

public interface IUserBlockRpcClient
{
    /// <summary>
    /// Users the given user blocked or was blocked by. Returns null on timeout or error
    /// so callers can tell "unknown" apart from "blocks nobody".
    /// </summary>
    Task<List<Guid>?> GetBlockRelatedUserIdsAsync(Guid userId, CancellationToken cancellationToken = default);
}

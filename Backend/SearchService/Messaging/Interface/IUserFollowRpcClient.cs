namespace SearchService.Messaging.Interface;

public interface IUserFollowRpcClient
{
    /// <summary>Trả null khi UserService không trả lời kịp.</summary>
    Task<Guid[]?> GetFollowingIdsAsync(Guid userId, CancellationToken ct = default);
}

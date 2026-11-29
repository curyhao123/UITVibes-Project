namespace SearchService.Messaging.Interface;

public interface IUserBlockRpcClient
{
    /// <summary>Gồm cả hai chiều (mình block và block mình); null khi timeout hoặc UserService báo lỗi.</summary>
    Task<Guid[]?> GetBlockedUserIdsAsync(Guid userId, CancellationToken ct = default);
}

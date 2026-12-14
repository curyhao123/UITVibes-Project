using UserService.DTOs;

namespace UserService.Messaging.Interface
{
    public interface IUserAffinityRpcClient
    {
        Task<UserAffinityRpcResponse?> GetAffinityAsync(Guid userId, CancellationToken cancellationToken = default);
    }
}

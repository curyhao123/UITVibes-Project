using PostService.DTOs;

namespace PostService.ServiceLayer.Interface;

public interface IUserAffinityService
{
    Task<UserAffinityRpcResponse> GetAffinityAsync(Guid userId, DateTime at, CancellationToken ct = default);
}

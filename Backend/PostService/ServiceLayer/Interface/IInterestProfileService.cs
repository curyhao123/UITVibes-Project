using PostService.DTOs;

namespace PostService.ServiceLayer.Interface;

public interface IInterestProfileService
{
    Task<ForYouProfile> BuildAsync(Guid userId, DateTime at, CancellationToken ct = default);
}

using SearchService.DTOs;

namespace SearchService.ServiceLayer.Interface;

public interface ISearchVisibilityService
{
    Task<VisibilityFilter> GetFilterAsync(Guid userId, CancellationToken ct = default);
}
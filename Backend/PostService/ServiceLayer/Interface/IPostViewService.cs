using PostService.DTOs;

namespace PostService.ServiceLayer.Interface;

public interface IPostViewService
{
    Task RecordViewsAsync(Guid userId, IReadOnlyCollection<PostViewEntry> views);
}

namespace PostService.ServiceLayer.Interface;

public interface IForYouSnapshotStore
{
    Task<List<Guid>?> GetAsync(Guid userId, DateTime snapshotAt);
    Task SaveAsync(Guid userId, DateTime snapshotAt, List<Guid> rankedPostIds);
}

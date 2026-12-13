namespace PostService.ServiceLayer.Interface;

public interface IForYouRankingService
{
    Task<List<Guid>> RankAsync(Guid userId, IReadOnlyCollection<Guid> blockedUserIds, DateTime rankedAt);
}

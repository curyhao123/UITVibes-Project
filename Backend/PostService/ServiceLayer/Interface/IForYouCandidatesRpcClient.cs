using PostService.DTOs;

namespace PostService.ServiceLayer.Interface;

public interface IForYouCandidatesRpcClient
{
    /// <summary>Post id to similarity from SearchService; null when it fails or times out.</summary>
    Task<IReadOnlyDictionary<Guid, double>?> GetCandidatesAsync(ForYouCandidatesRpcRequest request, CancellationToken cancellationToken = default);
}

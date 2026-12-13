using SearchService.DTOs;

namespace SearchService.ServiceLayer.Interface;

public interface IForYouCandidateService
{
    Task<List<ForYouCandidate>> GetCandidatesAsync(ForYouCandidatesRpcRequest request, CancellationToken ct = default);
}

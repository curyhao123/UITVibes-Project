using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

/// <summary>
/// Finds posts whose content is close to what the viewer engaged with: the weighted mean of the
/// seed posts' embeddings is the interest vector, and the nearest indexed posts become candidates.
/// </summary>
public class ForYouCandidateService : IForYouCandidateService
{
    public const int MaxSeeds = 300;
    public const int MaxLimit = 300;

    private readonly IPostChunkRepository _repository;

    public ForYouCandidateService(IPostChunkRepository repository)
    {
        _repository = repository;
    }

    public async Task<List<ForYouCandidate>> GetCandidatesAsync(ForYouCandidatesRpcRequest request, CancellationToken ct = default)
    {
        var seeds = request.Seeds
            .Where(s => s.Weight > 0)
            .GroupBy(s => s.PostId)
            .Select(g => (PostId: g.Key, Weight: g.Sum(s => s.Weight)))
            .OrderByDescending(s => s.Weight)
            .Take(MaxSeeds)
            .ToList();
        if (seeds.Count == 0)
            return [];

        var seedIds = seeds.Select(s => s.PostId).ToList();
        var embeddings = await _repository.GetPostEmbeddingsAsync(seedIds, ct);
        var interest = BuildInterestVector(seeds, embeddings);
        if (interest is null)
            return [];

        var filter = new VisibilityFilter(request.UserId, request.FollowingIds, request.BlockedUserIds);
        var similar = await _repository.SearchSimilarPostsAsync(
            interest, filter, seedIds, request.Since, Math.Clamp(request.Limit, 1, MaxLimit), ct);

        return similar.Select(s => new ForYouCandidate { PostId = s.PostId, Similarity = s.Similarity }).ToList();
    }

    public static float[]? BuildInterestVector(
        IReadOnlyList<(Guid PostId, double Weight)> seeds,
        IReadOnlyDictionary<Guid, float[]> embeddings)
    {
        double[]? sum = null;
        foreach (var (postId, weight) in seeds)
        {
            if (!embeddings.TryGetValue(postId, out var embedding))
                continue;
            var norm = Norm(embedding);
            if (norm == 0)
                continue;

            sum ??= new double[embedding.Length];
            if (embedding.Length != sum.Length)
                continue;
            for (var i = 0; i < sum.Length; i++)
                sum[i] += weight * embedding[i] / norm;
        }

        if (sum is null)
            return null;
        var total = Math.Sqrt(sum.Sum(v => v * v));
        return total == 0 ? null : sum.Select(v => (float)(v / total)).ToArray();
    }

    private static double Norm(float[] vector) => Math.Sqrt(vector.Sum(v => (double)v * v));
}

using Microsoft.Extensions.Options;
using SearchService.Configurations;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public class HybridSearchService : ISearchService
{
    private const int MaxQueryLength = 1000;
    private const int MaxChunksPerTargetForAsk = 2;

    private readonly IPostChunkRepository _chunkRepository;
    private readonly IEmbeddingClient _embeddingClient;
    private readonly IRerankClient _rerankClient;
    private readonly ISearchVisibilityService _visibilityService;
    private readonly SearchOptions _options;
    private readonly ILogger<HybridSearchService> _logger;

    public HybridSearchService(
        IPostChunkRepository chunkRepository,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        ISearchVisibilityService visibilityService,
        IOptions<SearchOptions> options,
        ILogger<HybridSearchService> logger)
    {
        _chunkRepository = chunkRepository;
        _embeddingClient = embeddingClient;
        _rerankClient = rerankClient;
        _visibilityService = visibilityService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<SearchResponse> SearchAsync(Guid userId, SearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = NormalizeAndValidateQuery(request.Query);
        var take = ResolveSearchLimit(request.Limit);

        var (fused, embedFallback) = await FetchAndFuseCandidatesAsync(userId, query, request.TargetType, ct);
        if (fused.Count == 0)
            return new SearchResponse { Items = [], IsFallback = embedFallback };

        // Gom theo bài trước khi cắt RerankTopN để một bài dài không chiếm hết slot rerank.
        var topPerTarget = fused
            .GroupBy(x => (x.Candidate.TargetId, x.Candidate.TargetType))
            .Select(g => g.First())
            .Take(_options.RerankTopN)
            .ToList();

        var (scored, rerankSucceeded) = await RerankOrFallbackAsync(query, topPerTarget, ct);

        var items = scored
            .Take(take)
            .Select(x => new SearchResultItemDto
            {
                TargetId = x.Candidate.TargetId,
                TargetType = x.Candidate.TargetType,
                AuthorId = x.Candidate.AuthorId,
                Content = x.Candidate.Content,
                Hashtags = x.Candidate.Hashtags,
                CreatedAt = x.Candidate.CreatedAt,
                Score = Math.Round(x.Score, 6)
            })
            .ToList();

        return new SearchResponse
        {
            Items = items,
            IsFallback = embedFallback || !rerankSucceeded
        };
    }

    public async Task<AskRetrievalResult> RetrieveForAskAsync(Guid userId, string query, CancellationToken ct = default)
    {
        var normalized = NormalizeAndValidateQuery(query);

        var (fused, embedFallback) = await FetchAndFuseCandidatesAsync(userId, normalized, null, ct);
        if (fused.Count == 0)
            return new AskRetrievalResult { Chunks = [], IsReranked = false };

        // Mỗi bài giữ tối đa 2 đoạn để LLM có đủ ngữ cảnh mà không bị trùng lặp.
        var candidates = fused
            .GroupBy(x => (x.Candidate.TargetId, x.Candidate.TargetType))
            .SelectMany(g => g.Take(MaxChunksPerTargetForAsk))
            .Take(_options.RerankTopN)
            .ToList();

        var (scored, rerankSucceeded) = await RerankOrFallbackAsync(normalized, candidates, ct);

        var chunks = scored
            .Take(_options.AskTopK)
            .Select(x => new RankedChunkDto
            {
                ChunkId = x.Candidate.Id,
                TargetId = x.Candidate.TargetId,
                TargetType = x.Candidate.TargetType,
                ChunkIndex = x.Candidate.ChunkIndex,
                AuthorId = x.Candidate.AuthorId,
                Content = x.Candidate.Content,
                Score = Math.Round(x.Score, 6)
            })
            .ToList();

        return new AskRetrievalResult
        {
            Chunks = chunks,
            IsReranked = rerankSucceeded && !embedFallback
        };
    }

    private async Task<(List<(ChunkCandidate Candidate, double Score)> Results, bool RerankSucceeded)> RerankOrFallbackAsync(
        string query,
        IReadOnlyList<FusedCandidate> candidates,
        CancellationToken ct)
    {
        try
        {
            var texts = candidates.Select(c => c.Candidate.Content).ToList();
            var reranked = await _rerankClient.RerankAsync(query, texts, ct);

            var ordered = reranked
                .Where(r => r.Index >= 0 && r.Index < candidates.Count)
                .OrderByDescending(r => r.Score)
                .Select(r => (candidates[r.Index].Candidate, Score: (double)r.Score))
                .ToList();

            return (ordered, true);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "TEI rerank failed, falling back to RRF score order");
            var fallback = candidates
                .Select(c => (c.Candidate, c.RrfScore))
                .ToList();
            return (fallback, false);
        }
    }

    private string NormalizeAndValidateQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Search query must not be empty.", nameof(query));

        var trimmed = query.Trim();
        if (trimmed.Length > MaxQueryLength)
            throw new ArgumentException($"Search query must not exceed {MaxQueryLength} characters.", nameof(query));

        return trimmed;
    }

    private int ResolveSearchLimit(int? requestedLimit)
    {
        if (requestedLimit is null)
            return _options.SearchTopK;

        if (requestedLimit <= 0 || requestedLimit > 50)
            throw new ArgumentException("Limit must be between 1 and 50.", nameof(requestedLimit));

        return requestedLimit.Value;
    }

    private async Task<(List<FusedCandidate> Candidates, bool EmbedFallback)> FetchAndFuseCandidatesAsync(
        Guid userId,
        string query,
        ChunkTargetType? targetType,
        CancellationToken ct)
    {
        var filterTask = _visibilityService.GetFilterAsync(userId, ct);
        var embedTask = TryEmbedQueryAsync(query, ct);

        await Task.WhenAll(filterTask, embedTask);

        var filter = await filterTask;
        var queryEmbedding = await embedTask;
        var embedFallback = queryEmbedding is null;

        var fullTextTask = _chunkRepository.SearchByFullTextAsync(
            query, filter, targetType, _options.KeywordTopK, ct);
        var trigramTask = _chunkRepository.SearchByTrigramAsync(
            query, filter, targetType, _options.KeywordTopK, ct);
        var vectorTask = queryEmbedding is not null
            ? _chunkRepository.SearchByVectorAsync(queryEmbedding, filter, targetType, _options.VectorTopK, ct)
            : Task.FromResult<IReadOnlyList<ChunkCandidate>>([]);

        await Task.WhenAll(vectorTask, fullTextTask, trigramTask);

        var fused = FuseWithRrf(
            [await vectorTask, await fullTextTask, await trigramTask],
            _options.RrfK);

        return (fused, embedFallback);
    }

    private async Task<float[]?> TryEmbedQueryAsync(string query, CancellationToken ct)
    {
        try
        {
            return await _embeddingClient.EmbedAsync(query, ct);
        }
        // Bắt cả TaskCanceledException do HttpClient timeout khi client chưa huỷ request.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "TEI embed failed for search query, falling back to full-text and trigram");
            return null;
        }
    }

    private static List<FusedCandidate> FuseWithRrf(
        IReadOnlyList<IReadOnlyList<ChunkCandidate>> rankedLists, int rrfK)
    {
        var map = new Dictionary<Guid, (ChunkCandidate Candidate, double Score)>();

        foreach (var list in rankedLists)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var candidate = list[i];
                var contribution = 1.0 / (rrfK + i + 1);

                if (map.TryGetValue(candidate.Id, out var existing))
                    map[candidate.Id] = (existing.Candidate, existing.Score + contribution);
                else
                    map[candidate.Id] = (candidate, contribution);
            }
        }

        return map.Values
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Candidate.CreatedAt)
            .Select(x => new FusedCandidate(x.Candidate, x.Score))
            .ToList();
    }

    private readonly record struct FusedCandidate(ChunkCandidate Candidate, double RrfScore);
}

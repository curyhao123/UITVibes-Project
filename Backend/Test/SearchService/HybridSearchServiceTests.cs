using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using SearchService.Configurations;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class HybridSearchServiceTests
{
    private readonly Mock<IPostChunkRepository> _repo = new();
    private readonly Mock<IEmbeddingClient> _embedding = new();
    private readonly Mock<IRerankClient> _rerank = new();
    private readonly Mock<ISearchVisibilityService> _visibility = new();
    private readonly HybridSearchService _service;

    private readonly Guid _viewerId = Guid.NewGuid();

    public HybridSearchServiceTests()
    {
        _embedding.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new float[] { 1, 0, 0 });
        _embedding.Setup(e => e.EmbedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<float[]> { new float[] { 1, 0, 0 } });

        _rerank.Setup(r => r.RerankAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> texts, CancellationToken _) =>
                texts.Select((_, i) => new RerankResult(i, (float)(1.0 - i * 0.1))).ToList());

        _visibility.Setup(v => v.GetFilterAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VisibilityFilter(_viewerId, [], []));

        _service = new HybridSearchService(
            _repo.Object, _embedding.Object, _rerank.Object, _visibility.Object,
            Options.Create(new SearchOptions()),
            NullLogger<HybridSearchService>.Instance);
    }

    private static ChunkCandidate Candidate(Guid targetId, int index = 0, string content = "Lịch thi cuối kỳ") =>
        new(Guid.NewGuid(), targetId, ChunkTargetType.Post, index, Guid.NewGuid(), content, [], DateTime.UtcNow);

    [Fact]
    public async Task SearchAsync_ReturnsTopK_Items()
    {
        var targetId = Guid.NewGuid();
        _repo.Setup(r => r.SearchByVectorAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate> { Candidate(targetId) });
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var response = await _service.SearchAsync(_viewerId, new SearchRequest { Query = "lịch thi" });

        Assert.Single(response.Items);
        Assert.Equal(targetId, response.Items[0].TargetId);
        Assert.False(response.IsFallback);
    }

    [Fact]
    public async Task SearchAsync_EmptyQuery_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SearchAsync(_viewerId, new SearchRequest { Query = "  " }));
    }

    [Fact]
    public async Task SearchAsync_InvalidLimit_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SearchAsync(_viewerId, new SearchRequest { Query = "lich", Limit = 0 }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SearchAsync(_viewerId, new SearchRequest { Query = "lich", Limit = 999 }));
    }

    [Fact]
    public async Task SearchAsync_EmbeddingFails_FallsBackToKeywordOnly()
    {
        _embedding.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("TEI down"));

        var targetId = Guid.NewGuid();
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate> { Candidate(targetId) });
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var response = await _service.SearchAsync(_viewerId, new SearchRequest { Query = "lịch thi" });

        Assert.True(response.IsFallback);
        Assert.Single(response.Items);
        _repo.Verify(r => r.SearchByVectorAsync(
            It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SearchAsync_RerankFails_FallsBackToRrfOrder()
    {
        _rerank.Setup(r => r.RerankAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("rerank down"));

        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        _repo.Setup(r => r.SearchByVectorAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate> { Candidate(first), Candidate(second) });
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var response = await _service.SearchAsync(_viewerId, new SearchRequest { Query = "lịch thi" });

        Assert.True(response.IsFallback);
        Assert.Equal(2, response.Items.Count);
        Assert.Equal(first, response.Items[0].TargetId);
    }

    [Fact]
    public async Task SearchAsync_DeduplicatesByTarget_BeforeRerank()
    {
        var targetId = Guid.NewGuid();
        var chunkA = Candidate(targetId, 0);
        var chunkB = Candidate(targetId, 1);

        _repo.Setup(r => r.SearchByVectorAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate> { chunkA, chunkB });
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        await _service.SearchAsync(_viewerId, new SearchRequest { Query = "lịch thi" });

        _rerank.Verify(r => r.RerankAsync(
            It.IsAny<string>(),
            It.Is<IReadOnlyList<string>>(texts => texts.Count == 1),
            It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RetrieveForAskAsync_LimitsToAskTopK()
    {
        var chunks = Enumerable.Range(0, 8).Select(i => Candidate(Guid.NewGuid(), i)).ToList();
        _repo.Setup(r => r.SearchByVectorAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(chunks);
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var result = await _service.RetrieveForAskAsync(_viewerId, "lịch thi");

        Assert.Equal(5, result.Chunks.Count);
        Assert.True(result.IsReranked);
    }

    [Fact]
    public async Task RetrieveForAskAsync_EmbeddingFailsButRerankSucceeds_ReportsReranked()
    {
        _embedding.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("embedding down"));
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate> { Candidate(Guid.NewGuid()) });
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var result = await _service.RetrieveForAskAsync(_viewerId, "lịch thi");

        Assert.True(result.IsReranked);
        Assert.Single(result.Chunks);
        Assert.Equal(1.0, result.Chunks[0].Score);
    }

    [Fact]
    public async Task RetrieveForAskAsync_EmptyQuery_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.RetrieveForAskAsync(_viewerId, "   "));
    }

    [Fact]
    public async Task RetrieveForAskAsync_NoResults_ReturnsEmpty()
    {
        _repo.Setup(r => r.SearchByVectorAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByFullTextAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());
        _repo.Setup(r => r.SearchByTrigramAsync(It.IsAny<string>(), It.IsAny<VisibilityFilter>(), It.IsAny<ChunkTargetType?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChunkCandidate>());

        var result = await _service.RetrieveForAskAsync(_viewerId, "abc");

        Assert.Empty(result.Chunks);
        Assert.False(result.IsReranked);
    }
}

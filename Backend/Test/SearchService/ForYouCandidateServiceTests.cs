using Moq;
using SearchService.DTOs;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class ForYouCandidateServiceTests
{
    private readonly Mock<IPostChunkRepository> _repo = new();
    private readonly ForYouCandidateService _service;
    private readonly Guid _viewer = Guid.NewGuid();

    public ForYouCandidateServiceTests()
    {
        _service = new ForYouCandidateService(_repo.Object);
    }

    [Fact]
    public void BuildInterestVector_WeightsNormalizedEmbeddingsAndNormalizesResult()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var embeddings = new Dictionary<Guid, float[]> { [a] = [2f, 0f], [b] = [0f, 5f] };

        var vector = ForYouCandidateService.BuildInterestVector([(a, 3), (b, 1)], embeddings);

        Assert.NotNull(vector);
        Assert.Equal(3 / Math.Sqrt(10), vector[0], 5);
        Assert.Equal(1 / Math.Sqrt(10), vector[1], 5);
    }

    [Fact]
    public void BuildInterestVector_WithoutEmbeddings_ReturnsNull()
    {
        Assert.Null(ForYouCandidateService.BuildInterestVector([(Guid.NewGuid(), 1)], new Dictionary<Guid, float[]>()));
    }

    [Fact]
    public async Task GetCandidatesAsync_SearchesNearInterestExcludingSeedsWithViewerFilter()
    {
        var seed = Guid.NewGuid();
        var followed = Guid.NewGuid();
        var blocked = Guid.NewGuid();
        var since = DateTime.UtcNow.AddDays(-30);
        var similar = Guid.NewGuid();
        _repo.Setup(r => r.GetPostEmbeddingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, float[]> { [seed] = [0f, 3f] });
        _repo.Setup(r => r.SearchSimilarPostsAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(),
                It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([(similar, 0.82)]);

        var result = await _service.GetCandidatesAsync(new ForYouCandidatesRpcRequest
        {
            UserId = _viewer,
            Seeds = [new ForYouSeedPost { PostId = seed, Weight = 2 }],
            FollowingIds = [followed],
            BlockedUserIds = [blocked],
            Since = since,
            Limit = 5000
        });

        var candidate = Assert.Single(result);
        Assert.Equal(similar, candidate.PostId);
        Assert.Equal(0.82, candidate.Similarity);
        _repo.Verify(r => r.SearchSimilarPostsAsync(
            It.Is<float[]>(v => v[0] == 0f && v[1] == 1f),
            It.Is<VisibilityFilter>(f => f.ViewerId == _viewer && f.FollowingIds.SequenceEqual(new[] { followed })
                                      && f.BlockedUserIds.SequenceEqual(new[] { blocked }) && !f.PublicOnly),
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { seed })),
            since,
            ForYouCandidateService.MaxLimit,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetCandidatesAsync_WithoutPositiveSeeds_DoesNotQuery()
    {
        var result = await _service.GetCandidatesAsync(new ForYouCandidatesRpcRequest
        {
            UserId = _viewer,
            Seeds = [new ForYouSeedPost { PostId = Guid.NewGuid(), Weight = 0 }]
        });

        Assert.Empty(result);
        _repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetCandidatesAsync_WhenSeedsHaveNoEmbedding_ReturnsEmpty()
    {
        _repo.Setup(r => r.GetPostEmbeddingsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, float[]>());

        var result = await _service.GetCandidatesAsync(new ForYouCandidatesRpcRequest
        {
            UserId = _viewer,
            Seeds = [new ForYouSeedPost { PostId = Guid.NewGuid(), Weight = 1 }]
        });

        Assert.Empty(result);
        _repo.Verify(r => r.SearchSimilarPostsAsync(It.IsAny<float[]>(), It.IsAny<VisibilityFilter>(),
            It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

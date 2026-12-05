using Moq;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class SearchEvalRunnerTests
{
    private readonly Mock<ISearchService> _search = new();
    private readonly SearchEvalRunner _runner;
    private readonly Guid _viewerId = Guid.NewGuid();

    public SearchEvalRunnerTests()
    {
        _runner = new SearchEvalRunner(_search.Object);
    }

    private void SetupResults(params Guid[] targetIds) =>
        _search.Setup(s => s.SearchAsync(
                It.IsAny<Guid>(), It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchResponse
            {
                Items = targetIds.Select(id => new SearchResultItemDto
                {
                    TargetId = id,
                    TargetType = ChunkTargetType.Post,
                    AuthorId = Guid.NewGuid(),
                    Content = "nội dung",
                    CreatedAt = DateTime.UtcNow,
                    Score = 1.0
                }).ToList(),
                IsFallback = false
            });

    [Fact]
    public async Task RunAsync_CorrectResultAtRank1_MrrIsOne()
    {
        var expected = Guid.NewGuid();
        SetupResults(expected);

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "lich thi", ExpectedTargetIds = [expected] }],
            _viewerId);

        Assert.Equal(1.0, report.Mrr);
        Assert.Equal(1.0, report.RecallAt5);
        Assert.Equal(1.0, report.RecallAt10);
        Assert.Equal(0, report.MissCount);
    }

    [Fact]
    public async Task RunAsync_WrongResult_Misses()
    {
        SetupResults(Guid.NewGuid(), Guid.NewGuid());

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "lich thi", ExpectedTargetIds = [Guid.NewGuid()] }],
            _viewerId);

        Assert.Equal(0.0, report.RecallAt5);
        Assert.Equal(0.0, report.Mrr);
        Assert.Equal(1, report.MissCount);
    }

    [Fact]
    public async Task RunAsync_RelevantAtRank6_RecallAt5IsZeroButRecallAt10IsOne()
    {
        var expected = Guid.NewGuid();
        var others = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        SetupResults(others.Append(expected).ToArray());

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "lich thi", ExpectedTargetIds = [expected] }],
            _viewerId);

        Assert.Equal(0.0, report.RecallAt5);
        Assert.Equal(1.0, report.RecallAt10);
        Assert.Equal(1.0 / 6.0, report.Mrr, 6);
    }

    [Fact]
    public async Task RunAsync_DeduplicatesChunksOfSamePost_BeforeRanking()
    {
        var expected = Guid.NewGuid();
        // Cùng một bài xuất hiện ở 3 chunk liên tiếp → phải tính là 1 bài.
        SetupResults(expected, expected, expected);

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "lich thi", ExpectedTargetIds = [expected] }],
            _viewerId);

        Assert.Equal(1.0, report.Mrr);
    }

    [Fact]
    public async Task RunAsync_UnlabelledQuery_IsExcludedFromRecallDenominator()
    {
        SetupResults(Guid.NewGuid());

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "chưa gán nhãn", ExpectedTargetIds = [] }],
            _viewerId);

        Assert.Equal(1, report.TotalQueries);
        Assert.Equal(0.0, report.RecallAt5);
        // Không có nhãn nên không tính là miss.
        Assert.Equal(0, report.MissCount);
    }

    [Fact]
    public async Task RunAsync_SearchThrows_RecordsMissAndFallback()
    {
        _search.Setup(s => s.SearchAsync(
                It.IsAny<Guid>(), It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("TEI down"));

        var report = await _runner.RunAsync(
            [new SearchEvalQuery { Query = "lich thi", ExpectedTargetIds = [Guid.NewGuid()] }],
            _viewerId);

        Assert.Equal(1, report.MissCount);
        Assert.Equal(1, report.FallbackCount);
        Assert.Equal(0.0, report.Mrr);
    }

    [Fact]
    public async Task RunAsync_GroupsByCategory()
    {
        var expected = Guid.NewGuid();
        SetupResults(expected);

        var report = await _runner.RunAsync(
            [
                new SearchEvalQuery { Query = "a", Category = "lich-thi", ExpectedTargetIds = [expected] },
                new SearchEvalQuery { Query = "b", Category = "lich-thi", ExpectedTargetIds = [Guid.NewGuid()] },
                new SearchEvalQuery { Query = "c", Category = "khac", ExpectedTargetIds = [expected] }
            ],
            _viewerId);

        Assert.Equal(2, report.ByCategory["lich-thi"].TotalQueries);
        Assert.Equal(0.5, report.ByCategory["lich-thi"].RecallAt5);
        Assert.Equal(1, report.ByCategory["khac"].TotalQueries);
    }

    [Fact]
    public async Task RunAsync_EmptyQueries_ReturnsEmptyReport()
    {
        var report = await _runner.RunAsync([], _viewerId);

        Assert.Equal(0, report.TotalQueries);
        Assert.Equal(0.0, report.Mrr);
    }

    [Fact]
    public void BuildReport_ComputesPercentiles()
    {
        var results = Enumerable.Range(1, 100)
            .Select(i => new SearchEvalQueryResult
            {
                Query = $"q{i}",
                ExpectedTargetIds = [Guid.NewGuid()],
                FirstRelevantRank = 1,
                LatencyMs = i
            })
            .ToList();

        var report = _runner.BuildReport(results);

        Assert.Equal(50, report.P50LatencyMs);
        Assert.Equal(95, report.P95LatencyMs);
        Assert.Equal(99, report.P99LatencyMs);
    }

    [Fact]
    public void SeedQueries_CoverVariantsAndHaveNoEmptyQuery()
    {
        var queries = SearchEvalSeedQueries.All;

        Assert.NotEmpty(queries);
        Assert.All(queries, q => Assert.False(string.IsNullOrWhiteSpace(q.Query)));
        Assert.Equal(queries.Count, queries.Select(q => q.Query).Distinct().Count());

        // Phải có câu không dấu và câu hỏi dài để phản ánh người dùng thật.
        Assert.Contains(queries, q => q.Query.Contains("lich thi cuoi ky"));
        Assert.Contains(queries, q => q.Query.Length > 80);
        Assert.True(queries.Count >= 100, $"Cần ít nhất 100 câu, hiện có {queries.Count}.");
    }
}

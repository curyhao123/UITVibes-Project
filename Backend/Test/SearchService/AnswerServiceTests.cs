using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using SearchService.Configurations;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Exceptions;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class AnswerServiceTests
{
    private readonly Mock<ISearchService> _search = new();
    private readonly Mock<ILlmClient> _llm = new();
    private readonly Mock<IRedisCache> _cache = new();
    private readonly AnswerService _service;

    private readonly Guid _userId = Guid.NewGuid();

    public AnswerServiceTests()
    {
        _cache.Setup(c => c.GetStringAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        _service = new AnswerService(
            _search.Object, _llm.Object, _cache.Object,
            Options.Create(new SearchOptions { MinRerankScore = 0.3 }),
            Options.Create(new LlmOptions { CacheMinutes = 10 }),
            NullLogger<AnswerService>.Instance);
    }

    private void SetupRetrieval(params RankedChunkDto[] chunks) =>
        _search.Setup(s => s.RetrieveForAskAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AskRetrievalResult { Chunks = chunks, IsReranked = true });

    private static RankedChunkDto Chunk(double score = 0.9, Guid? targetId = null) => new()
    {
        ChunkId = Guid.NewGuid(),
        TargetId = targetId ?? Guid.NewGuid(),
        TargetType = ChunkTargetType.Post,
        ChunkIndex = 0,
        AuthorId = Guid.NewGuid(),
        Content = "Lịch thi cuối kỳ bắt đầu ngày 15/12.",
        Score = score
    };

    [Fact]
    public async Task AskAsync_EmptyQuestion_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AskAsync(_userId, "   "));
    }

    [Fact]
    public async Task AskAsync_NoChunks_ReturnsNotFound_WithoutCallingLlm()
    {
        SetupRetrieval();

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.False(result.Found);
        Assert.Contains("Không tìm thấy", result.Answer);
        _llm.Verify(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AskAsync_ScoreBelowThreshold_ReturnsNotFound_WithoutCallingLlm()
    {
        SetupRetrieval(Chunk(score: 0.1));

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.False(result.Found);
        _llm.Verify(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AskAsync_RerankUnavailable_ReturnsRelatedPosts()
    {
        var chunk = Chunk(score: 0.01);
        _search.Setup(s => s.RetrieveForAskAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AskRetrievalResult { Chunks = [chunk], IsReranked = false });

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.True(result.Found);
        Assert.True(result.IsFallback);
        Assert.Single(result.RelatedPosts);
        _llm.Verify(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AskAsync_ReturnsAnswerWithCitations()
    {
        var targetId = Guid.NewGuid();
        SetupRetrieval(Chunk(targetId: targetId));

        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Lịch thi bắt đầu ngày 15/12 [1].");

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.True(result.Found);
        Assert.False(result.IsFallback);
        Assert.Contains("15/12", result.Answer);
        Assert.Single(result.Citations);
        Assert.Equal(1, result.Citations[0].Index);
        Assert.Equal(targetId, result.Citations[0].TargetId);
    }

    [Fact]
    public async Task AskAsync_InvalidCitation_IsRemovedFromAnswer()
    {
        SetupRetrieval(Chunk());

        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Có [1] và [7].");

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.Contains("[1]", result.Answer);
        Assert.DoesNotContain("[7]", result.Answer);
        Assert.Single(result.Citations);
    }

    [Fact]
    public async Task AskAsync_NonNumericBracket_IsLeftUntouched()
    {
        SetupRetrieval(Chunk());

        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Có [1] và [abc].");

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.Contains("[abc]", result.Answer);
        Assert.Single(result.Citations);
    }

    [Fact]
    public async Task AskAsync_LlmFails_FallsBackToRelatedPosts()
    {
        SetupRetrieval(Chunk(score: 0.9));

        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LlmServiceException("LLM down"));

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.True(result.Found);
        Assert.True(result.IsFallback);
        Assert.Single(result.RelatedPosts);
    }

    [Fact]
    public async Task AskAsync_PromptContainsNumberedChunks()
    {
        SetupRetrieval(Chunk());

        string? userPrompt = null;
        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string prompt, CancellationToken _) => userPrompt = prompt)
            .ReturnsAsync("Câu trả lời [1].");

        await _service.AskAsync(_userId, "lich thi");

        Assert.NotNull(userPrompt);
        Assert.Contains("[1] <<<", userPrompt);
        Assert.Contains(">>>", userPrompt);
    }

    [Fact]
    public async Task AskAsync_CallsLlmOnce_WithOriginalQuestion()
    {
        SetupRetrieval(Chunk());

        string? userPrompt = null;
        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string prompt, CancellationToken _) => userPrompt = prompt)
            .ReturnsAsync("Câu trả lời [1].");

        await _service.AskAsync(_userId, "  lich thi cuoi ky  ");

        _llm.Verify(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Contains("Câu hỏi: lich thi cuoi ky", userPrompt);
        Assert.DoesNotContain("cuoi ky  ", userPrompt);
    }

    [Fact]
    public async Task AskAsync_CachesResult()
    {
        SetupRetrieval(Chunk());

        _llm.Setup(l => l.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Câu trả lời [1].");

        await _service.AskAsync(_userId, "lich thi");

        _cache.Verify(c => c.SetStringAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AskAsync_ReturnsCachedResult_WithoutCallingSearch()
    {
        var cached = System.Text.Json.JsonSerializer.Serialize(new AskAnswerResult
        {
            Answer = "Câu trả lời đã cache [1].",
            Found = true,
            Citations = []
        });

        _cache.Setup(c => c.GetStringAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cached);

        var result = await _service.AskAsync(_userId, "lich thi");

        Assert.Equal("Câu trả lời đã cache [1].", result.Answer);
        _search.Verify(s => s.RetrieveForAskAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SearchService.Controllers;
using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

public class SearchControllerTests
{
    private readonly Mock<ISearchService> _search = new();
    private readonly Mock<IAnswerService> _answer = new();

    private SearchController CreateController() =>
        new(_search.Object, _answer.Object, NullLogger<SearchController>.Instance);

    private static DefaultHttpContext ContextWithUser(Guid? userId)
    {
        var context = new DefaultHttpContext();
        if (userId is not null)
            context.Request.Headers["X-User-Id"] = userId.Value.ToString();
        return context;
    }

    [Fact]
    public async Task Search_MissingUserHeader_ReturnsUnauthorized()
    {
        var controller = CreateController();
        controller.ControllerContext = new ControllerContext { HttpContext = ContextWithUser(null) };

        var result = await controller.Search(new SearchRequest { Query = "lich thi" }, CancellationToken.None);

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        Assert.Contains("X-User-Id", unauthorized.Value!.ToString());
        _search.Verify(s => s.SearchAsync(
            It.IsAny<Guid>(), It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Search_EmptyGuidHeader_ReturnsUnauthorized()
    {
        var controller = CreateController();
        controller.ControllerContext = new ControllerContext { HttpContext = ContextWithUser(Guid.Empty) };

        var result = await controller.Search(new SearchRequest { Query = "lich thi" }, CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result);
    }

    [Fact]
    public async Task Search_InvalidGuidHeader_ReturnsUnauthorized()
    {
        var controller = CreateController();
        var context = new DefaultHttpContext();
        context.Request.Headers["X-User-Id"] = "not-a-guid";
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        var result = await controller.Search(new SearchRequest { Query = "lich thi" }, CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result);
    }

    [Fact]
    public async Task Search_ValidUser_ReturnsOk()
    {
        var userId = Guid.NewGuid();
        _search.Setup(s => s.SearchAsync(userId, It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SearchResponse { Items = [], IsFallback = false });

        var controller = CreateController();
        controller.ControllerContext = new ControllerContext { HttpContext = ContextWithUser(userId) };

        var result = await controller.Search(new SearchRequest { Query = "lich thi" }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task Search_InvalidQuery_ReturnsBadRequest()
    {
        var userId = Guid.NewGuid();
        _search.Setup(s => s.SearchAsync(
                userId, It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("Search query must not be empty."));

        var controller = CreateController();
        controller.ControllerContext = new ControllerContext { HttpContext = ContextWithUser(userId) };

        var result = await controller.Search(new SearchRequest { Query = "" }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Ask_MissingUserHeader_WritesUnauthorizedErrorEvent()
    {
        var controller = CreateController();
        var context = ContextWithUser(null);
        context.Response.Body = new MemoryStream();
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        await controller.Ask(new AskRequest { Question = "lich thi" }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        var body = ReadBody(context);
        Assert.Contains("event: error", body);
        Assert.Contains("X-User-Id", body);
    }

    [Fact]
    public async Task Ask_EmptyQuestion_WritesBadRequestErrorEvent()
    {
        var userId = Guid.NewGuid();
        var controller = CreateController();
        var context = ContextWithUser(userId);
        context.Response.Body = new MemoryStream();
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        await controller.Ask(new AskRequest { Question = "  " }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        var body = ReadBody(context);
        Assert.Contains("event: error", body);
    }

    [Fact]
    public async Task Ask_ValidRequest_StreamsMetaDeltaRelatedDoneEvents()
    {
        var userId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        _answer.Setup(a => a.AskAsync(userId, "lich thi", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AskAnswerResult
            {
                Answer = "Lịch thi ngày 15/12",
                Found = true,
                IsFallback = false,
                Citations = [],
                RelatedPosts =
                [
                    new AskCitationDto
                    {
                        Index = 1,
                        TargetId = targetId,
                        ChunkIndex = 0,
                        Content = "Lịch thi cuối kỳ",
                        Score = 0.9
                    }
                ]
            });

        var controller = CreateController();
        var context = ContextWithUser(userId);
        context.Response.Body = new MemoryStream();
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        await controller.Ask(new AskRequest { Question = "lich thi" }, CancellationToken.None);

        var body = ReadBody(context);
        Assert.Contains("event: meta", body);
        Assert.Contains("event: delta", body);
        Assert.Contains("event: related", body);
        Assert.Contains("event: done", body);
        Assert.Contains("Lịch thi ngày 15/12", body);
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }
}

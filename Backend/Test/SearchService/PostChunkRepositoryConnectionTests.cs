using Microsoft.EntityFrameworkCore;
using Moq;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Models;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

/// <summary>
/// Kiểm tra <see cref="PostChunkRepository"/> luôn lấy connection RIÊNG cho mỗi
/// truy vấn raw SQL.
/// <para>
/// Đây là fix cho lỗi HTTP 500 "A command is already in progress": trước đây cả 3
/// nhánh tìm kiếm (vector / full-text / trigram) chạy song song trên cùng connection
/// của DbContext, gây lỗi vì <c>NpgsqlConnection</c> không thread-safe.
/// </para>
/// </summary>
public class PostChunkRepositoryConnectionTests
{
    private readonly Mock<ISearchDbConnectionProvider> _provider = new();
    private readonly List<FakeDbConnection> _connections = [];

    public PostChunkRepositoryConnectionTests()
    {
        _provider.Setup(p => p.OpenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                var connection = new FakeDbConnection();
                _connections.Add(connection);
                return connection;
            });
    }

    [Fact]
    public async Task SearchByVectorAsync_UsesConnectionFromProvider_NotDbContext()
    {
        var repository = CreateRepository();

        await repository.SearchByVectorAsync(
            new float[] { 0.1f, 0.2f },
            new VisibilityFilter(Guid.NewGuid(), [], []),
            ChunkTargetType.Post,
            10,
            CancellationToken.None);

        Assert.Single(_connections);
        Assert.Single(_connections[0].ExecutedCommands);
    }

    [Fact]
    public async Task ParallelSearches_UseDistinctConnections()
    {
        var repository = CreateRepository();
        var filter = new VisibilityFilter(Guid.NewGuid(), [], []);

        // Chạy đồng thời y hệt cách HybridSearchService gọi Task.WhenAll.
        await Task.WhenAll(
            repository.SearchByVectorAsync(new float[] { 0.1f, 0.2f }, filter, null, 10, CancellationToken.None),
            repository.SearchByFullTextAsync("lich thi", filter, null, 10, CancellationToken.None),
            repository.SearchByTrigramAsync("lich thi", filter, null, 10, CancellationToken.None));

        // Mỗi truy vấn phải có connection riêng, nếu không sẽ lại lỗi
        // "A command is already in progress" khi chạy song song.
        Assert.Equal(3, _connections.Count);
        Assert.Equal(3, _connections.Distinct().Count());
        Assert.All(_connections, c => Assert.Single(c.ExecutedCommands));
    }

    [Fact]
    public async Task SequentialSearches_ReusePool_ButEachCallOpensItsOwn()
    {
        var repository = CreateRepository();
        var filter = new VisibilityFilter(Guid.NewGuid(), [], []);

        await repository.SearchByFullTextAsync("a", filter, null, 10, CancellationToken.None);
        await repository.SearchByTrigramAsync("b", filter, null, 10, CancellationToken.None);

        Assert.Equal(2, _connections.Count);
    }

    private PostChunkRepository CreateRepository()
    {
        // SearchDbContext giả: chỉ cần đủ để constructor nhận, các truy vấn raw
        // không dùng DbContext nữa.
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<SearchDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        return new PostChunkRepository(new SearchDbContext(options), _provider.Object);
    }
}

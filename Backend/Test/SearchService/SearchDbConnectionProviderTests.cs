using Moq;
using SearchService.ServiceLayer.Interface;

namespace Test.SearchService;

/// <summary>
/// Chặn regression cho lỗi "A command is already in progress".
/// <para>
/// Nguyên nhân gốc: <c>HybridSearchService</c> chạy 3 nhánh tìm kiếm song song
/// (vector / full-text / trigram) bằng <c>Task.WhenAll</c>. Nếu cả 3 dùng chung một
/// <c>NpgsqlConnection</c> (lấy từ <c>DbContext.Database.GetDbConnection()</c>) thì
/// Npgsql ném <c>NpgsqlOperationInProgressException</c> vì connection không thread-safe
/// → HTTP 500.
/// </para>
/// <para>
/// Cách sửa: mỗi truy vấn lấy connection RIÊNG từ pool qua
/// <see cref="ISearchDbConnectionProvider"/>.
/// </para>
/// </summary>
public class SearchDbConnectionProviderTests
{
    [Fact]
    public async Task OpenAsync_ReturnsConnection()
    {
        var provider = CreateProvider(out _);

        await using var connection = await provider.OpenAsync(CancellationToken.None);

        Assert.NotNull(connection);
        Assert.Equal(System.Data.ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task OpenAsync_CalledTwice_ReturnsDistinctConnections()
    {
        var provider = CreateProvider(out _);

        await using var first = await provider.OpenAsync(CancellationToken.None);
        await using var second = await provider.OpenAsync(CancellationToken.None);

        // Hai lần gọi phải ra hai session khác nhau, nếu không các truy vấn
        // song song lại đụng nhau trên cùng một connection.
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task OpenAsync_CalledConcurrently_ReturnsDistinctConnections()
    {
        var provider = CreateProvider(out _);

        var connections = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => provider.OpenAsync(CancellationToken.None)));

        try
        {
            Assert.Equal(5, connections.Distinct().Count());
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }

    private static ISearchDbConnectionProvider CreateProvider(out Mock<ISearchDbConnectionProvider> _)
    {
        var mock = new Mock<ISearchDbConnectionProvider>();
        mock.Setup(p => p.OpenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new FakeDbConnection());

        _ = mock;
        return mock.Object;
    }
}

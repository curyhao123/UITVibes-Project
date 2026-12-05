using System.Data.Common;
using Npgsql;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

/// <summary>
/// Cấp connection Postgres cho các truy vấn raw SQL của hybrid search.
/// <para>
/// Dùng <see cref="NpgsqlDataSource"/> (connection pool của Npgsql) thay vì
/// connection của <c>DbContext</c>: mỗi lần gọi sẽ lấy một connection riêng từ
/// pool nên các truy vấn vector / full-text / trigram chạy song song an toàn.
/// </para>
/// <para>
/// Các truy vấn raw chỉ đọc/thao tác cột text, uuid, int, text[] và timestamptz
/// (vector được cast từ text trong SQL) nên không cần đăng ký type mapping
/// pgvector trên data source này.
/// </para>
/// </summary>
public sealed class NpgsqlSearchDbConnectionProvider : ISearchDbConnectionProvider
{
    private readonly NpgsqlDataSource _dataSource;

    public NpgsqlSearchDbConnectionProvider(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<DbConnection> OpenAsync(CancellationToken ct = default) =>
        await _dataSource.OpenConnectionAsync(ct);
}

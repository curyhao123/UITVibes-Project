using System.Data.Common;

namespace SearchService.ServiceLayer.Interface;

/// <summary>
/// Cấp một connection Postgres riêng cho từng truy vấn raw SQL.
/// <para>
/// Lý do tồn tại: <c>NpgsqlConnection</c> KHÔNG thread-safe. Nếu nhiều truy vấn
/// chạy song song trên cùng một connection (ví dụ connection lấy từ
/// <c>DbContext.Database.GetDbConnection()</c>) thì Npgsql ném
/// <c>NpgsqlOperationInProgressException: A command is already in progress</c>.
/// </para>
/// <para>
/// Mỗi lần gọi <see cref="OpenAsync"/> phải trả về một connection riêng biệt
/// (mỗi connection là một session vật lý, được quản lý bởi connection pool).
/// </para>
/// </summary>
public interface ISearchDbConnectionProvider
{
    /// <summary>Mở một connection mới. Caller chịu trách nhiệm dispose.</summary>
    Task<DbConnection> OpenAsync(CancellationToken ct = default);
}

using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Models;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

public class PostChunkRepository : IPostChunkRepository
{
    private readonly SearchDbContext _db;
    private readonly ISearchDbConnectionProvider _connectionProvider;

    public PostChunkRepository(SearchDbContext db, ISearchDbConnectionProvider connectionProvider)
    {
        _db = db;
        _connectionProvider = connectionProvider;
    }

    public async Task ReplaceAsync(
        Guid targetId, ChunkTargetType targetType, IReadOnlyList<PostChunk> chunks, CancellationToken ct = default)
    {
        // Aspire bật retry-on-failure nên transaction tự mở phải chạy trong execution strategy.
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.PostChunks
                .Where(c => c.TargetId == targetId && c.TargetType == targetType)
                .ExecuteDeleteAsync(ct);
            _db.PostChunks.AddRange(chunks);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        _db.ChangeTracker.Clear();
    }

    public Task<int> RemoveAsync(Guid targetId, ChunkTargetType targetType, CancellationToken ct = default) =>
        _db.PostChunks
            .Where(c => c.TargetId == targetId && c.TargetType == targetType)
            .ExecuteDeleteAsync(ct);

    public Task<int> RemoveIndexedBeforeAsync(DateTime cutoff, CancellationToken ct = default) =>
        _db.PostChunks.Where(c => c.IndexedAt < cutoff).ExecuteDeleteAsync(ct);

    public Task<int> RemoveByAuthorAsync(Guid authorId, CancellationToken ct = default) =>
        _db.PostChunks.Where(c => c.AuthorId == authorId).ExecuteDeleteAsync(ct);

    public async Task<IReadOnlyList<ChunkCandidate>> SearchByVectorAsync(
        float[] queryEmbedding,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default)
    {
        var sql = $"""
            SELECT c.id, c.target_id, c.target_type, c.chunk_index, c.content,
                   c.author_id, c.hashtags, c.created_at
            FROM post_chunks c
            WHERE {VisibilityClause(filter)}
              AND c.embedding IS NOT NULL
              {TargetTypeClause(targetType)}
            ORDER BY c.embedding <=> CAST(@queryVector AS vector)
            LIMIT @limit
            """;

        var parameters = new List<NpgsqlParameter>
        {
            new("queryVector", NpgsqlDbType.Text) { Value = ToVectorLiteral(queryEmbedding) }
        };

        return await QueryAsync(sql, parameters, filter, targetType, limit, ct);
    }

    public async Task<IReadOnlyList<ChunkCandidate>> SearchByFullTextAsync(
        string query,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default)
    {
        var sql = $"""
            SELECT c.id, c.target_id, c.target_type, c.chunk_index, c.content,
                   c.author_id, c.hashtags, c.created_at
            FROM post_chunks c
            WHERE {VisibilityClause(filter)}
              AND c.search_tsv @@ plainto_tsquery('simple', f_unaccent(@query))
              {TargetTypeClause(targetType)}
            ORDER BY ts_rank(c.search_tsv, plainto_tsquery('simple', f_unaccent(@query))) DESC, c.created_at DESC
            LIMIT @limit
            """;

        var parameters = new List<NpgsqlParameter>
        {
            new("query", NpgsqlDbType.Text) { Value = query }
        };

        return await QueryAsync(sql, parameters, filter, targetType, limit, ct);
    }

    public async Task<IReadOnlyList<ChunkCandidate>> SearchByTrigramAsync(
        string query,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default)
    {
        var sql = $"""
            SELECT c.id, c.target_id, c.target_type, c.chunk_index, c.content,
                   c.author_id, c.hashtags, c.created_at
            FROM post_chunks c
            WHERE {VisibilityClause(filter)}
              AND word_similarity(f_unaccent(@query), f_unaccent(c.content)) > 0.1
              {TargetTypeClause(targetType)}
            ORDER BY word_similarity(f_unaccent(@query), f_unaccent(c.content)) DESC, c.created_at DESC
            LIMIT @limit
            """;

        var parameters = new List<NpgsqlParameter>
        {
            new("query", NpgsqlDbType.Text) { Value = query }
        };

        return await QueryAsync(sql, parameters, filter, targetType, limit, ct);
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Điều kiện quyền xem: Public ai cũng thấy; Followers chỉ khi là tác giả hoặc
    /// người đang follow tác giả; tác giả bị chặn (hai chiều) luôn bị loại.
    /// Khi <see cref="VisibilityFilter.PublicOnly"/> bật (không lấy được danh sách
    /// block) → chỉ còn nội dung Public.
    /// </summary>
    private static string VisibilityClause(VisibilityFilter filter)
    {
        if (filter.PublicOnly)
            return "c.visibility = 0";

        return """
            ((c.visibility = 0)
              OR (c.visibility = 1 AND (c.author_id = @viewerId OR @followingIds @> ARRAY[c.author_id])))
            AND NOT (c.author_id = ANY(@blockedIds))
            """;
    }

    private static string TargetTypeClause(ChunkTargetType? targetType) =>
        targetType is null ? string.Empty : "AND c.target_type = @targetType";

    private static string ToVectorLiteral(float[] embedding) =>
        "[" + string.Join(",", embedding.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]";

    private async Task<IReadOnlyList<ChunkCandidate>> QueryAsync(
        string sql,
        List<NpgsqlParameter> extraParameters,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct)
    {
        var parameters = new List<NpgsqlParameter>
        {
            new("viewerId", NpgsqlDbType.Uuid) { Value = filter.ViewerId },
            new("followingIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = filter.FollowingIds },
            new("blockedIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = filter.BlockedUserIds },
            new("limit", NpgsqlDbType.Integer) { Value = limit }
        };

        if (targetType is not null)
            parameters.Add(new NpgsqlParameter("targetType", NpgsqlDbType.Smallint) { Value = (short)targetType.Value });

        parameters.AddRange(extraParameters);

        // Mỗi truy vấn lấy connection RIÊNG từ pool. Nếu dùng chung connection của
        // DbContext, các nhánh tìm kiếm chạy song song (Task.WhenAll) sẽ đụng nhau
        // và Npgsql ném "A command is already in progress".
        await using var connection = await _connectionProvider.OpenAsync(ct);

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters)
            command.Parameters.Add(parameter);

        var results = new List<ChunkCandidate>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(new ChunkCandidate(
                reader.GetGuid(0),
                reader.GetGuid(1),
                (ChunkTargetType)reader.GetInt16(2),
                reader.GetInt32(3),
                reader.GetGuid(5),
                reader.GetString(4),
                reader.IsDBNull(6) ? [] : reader.GetFieldValue<string[]>(6).ToList(),
                reader.GetFieldValue<DateTime>(7)));
        }

        return results;
    }
}

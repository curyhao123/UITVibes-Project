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
    private const int SimilarPostsMaxChunks = 600;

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

    public async Task<IReadOnlyDictionary<Guid, float[]>> GetPostEmbeddingsAsync(
        IReadOnlyCollection<Guid> postIds,
        CancellationToken ct = default)
    {
        var result = new Dictionary<Guid, float[]>();
        if (postIds.Count == 0)
            return result;

        const string sql = """
            SELECT c.target_id, avg(c.embedding)::text
            FROM post_chunks c
            WHERE c.target_type = 1
              AND c.target_id = ANY(@postIds)
              AND c.embedding IS NOT NULL
            GROUP BY c.target_id
            """;

        await using var connection = await _connectionProvider.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new NpgsqlParameter("postIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = postIds.ToArray() });

        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            result[reader.GetGuid(0)] = ParseVectorLiteral(reader.GetString(1));

        return result;
    }

    public async Task<IReadOnlyList<(Guid PostId, double Similarity)>> SearchSimilarPostsAsync(
        float[] embedding,
        VisibilityFilter filter,
        IReadOnlyCollection<Guid> excludePostIds,
        DateTime since,
        int limit,
        CancellationToken ct = default)
    {
        // HNSW stops after ef_search rows, before the WHERE filters run, so widen it for this query only.
        var chunkLimit = Math.Min(limit * 2, SimilarPostsMaxChunks);
        var sql = $"""
            SELECT x.target_id, MAX(1 - x.distance) AS similarity
            FROM (
                SELECT c.target_id, c.embedding <=> CAST(@queryVector AS vector) AS distance
                FROM post_chunks c
                WHERE {VisibilityClause(filter)}
                  AND c.embedding IS NOT NULL
                  AND c.target_type = 1
                  AND c.author_id <> @viewerId
                  AND c.created_at >= @since
                  AND NOT (c.target_id = ANY(@excludeIds))
                ORDER BY c.embedding <=> CAST(@queryVector AS vector)
                LIMIT @chunkLimit
            ) x
            GROUP BY x.target_id
            ORDER BY similarity DESC
            LIMIT @limit
            """;

        await using var connection = await _connectionProvider.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using (var setEf = connection.CreateCommand())
        {
            setEf.Transaction = transaction;
            setEf.CommandText = $"SET LOCAL hnsw.ef_search = {SimilarPostsMaxChunks}";
            await setEf.ExecuteNonQueryAsync(ct);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddRange(VisibilityParameters(filter).ToArray());
        command.Parameters.Add(new NpgsqlParameter("queryVector", NpgsqlDbType.Text) { Value = ToVectorLiteral(embedding) });
        command.Parameters.Add(new NpgsqlParameter("since", NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(since, DateTimeKind.Utc) });
        command.Parameters.Add(new NpgsqlParameter("excludeIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = excludePostIds.ToArray() });
        command.Parameters.Add(new NpgsqlParameter("chunkLimit", NpgsqlDbType.Integer) { Value = chunkLimit });
        command.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = limit });

        var results = new List<(Guid, double)>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                results.Add((reader.GetGuid(0), reader.GetDouble(1)));
        }

        await transaction.CommitAsync(ct);
        return results;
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

    private static float[] ParseVectorLiteral(string literal) =>
        literal.Trim('[', ']')
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => float.Parse(v, CultureInfo.InvariantCulture))
            .ToArray();

    private static List<NpgsqlParameter> VisibilityParameters(VisibilityFilter filter) =>
    [
        new("viewerId", NpgsqlDbType.Uuid) { Value = filter.ViewerId },
        new("followingIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = filter.FollowingIds },
        new("blockedIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = filter.BlockedUserIds }
    ];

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
        var parameters = VisibilityParameters(filter);
        parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = limit });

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

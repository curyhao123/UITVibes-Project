using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Models;

namespace SearchService.ServiceLayer.Interface;

public interface IPostChunkRepository
{
    /// <summary>Xoá các đoạn cũ của target rồi ghi các đoạn mới trong một transaction.</summary>
    Task ReplaceAsync(Guid targetId, ChunkTargetType targetType, IReadOnlyList<PostChunk> chunks, CancellationToken ct = default);

    Task<int> RemoveAsync(Guid targetId, ChunkTargetType targetType, CancellationToken ct = default);

    Task<int> RemoveIndexedBeforeAsync(DateTime cutoff, CancellationToken ct = default);

    /// <summary>Xoá toàn bộ đoạn của một tác giả (dùng khi tài khoản bị ban).</summary>
    Task<int> RemoveByAuthorAsync(Guid authorId, CancellationToken ct = default);

    /// <summary>Tìm theo ngữ nghĩa (pgvector cosine) trong phạm vi người xem được thấy.</summary>
    Task<IReadOnlyList<ChunkCandidate>> SearchByVectorAsync(
        float[] queryEmbedding,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default);

    /// <summary>Embedding trung bình các đoạn của từng bài (chỉ Post); bài chưa có embedding bị bỏ qua.</summary>
    Task<IReadOnlyDictionary<Guid, float[]>> GetPostEmbeddingsAsync(
        IReadOnlyCollection<Guid> postIds,
        CancellationToken ct = default);

    /// <summary>Các bài (Post) gần vector nhất trong phạm vi người xem được thấy, trừ bài của chính họ và bài bị loại.</summary>
    Task<IReadOnlyList<(Guid PostId, double Similarity)>> SearchSimilarPostsAsync(
        float[] embedding,
        VisibilityFilter filter,
        IReadOnlyCollection<Guid> excludePostIds,
        DateTime since,
        int limit,
        CancellationToken ct = default);

    /// <summary>Tìm bằng full-text (ts_rank trên search_tsv) trong phạm vi người xem được thấy.</summary>
    Task<IReadOnlyList<ChunkCandidate>> SearchByFullTextAsync(
        string query,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default);

    /// <summary>Tìm bằng trigram (word_similarity) trong phạm vi người xem được thấy.</summary>
    Task<IReadOnlyList<ChunkCandidate>> SearchByTrigramAsync(
        string query,
        VisibilityFilter filter,
        ChunkTargetType? targetType,
        int limit,
        CancellationToken ct = default);
}

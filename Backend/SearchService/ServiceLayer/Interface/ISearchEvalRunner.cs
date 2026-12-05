using SearchService.DTOs;

namespace SearchService.ServiceLayer.Interface;

/// <summary>
/// Chạy bộ truy vấn đánh giá và tính Recall@5/10, MRR, độ trễ p50/p95/p99.
/// Dùng cho mục 5.3 của roadmap RAG.
/// </summary>
public interface ISearchEvalRunner
{
    Task<SearchEvalReport> RunAsync(
        IReadOnlyList<SearchEvalQuery> queries,
        Guid userId,
        int limit = 10,
        CancellationToken ct = default);

    /// <summary>Tính số liệu từ các kết quả đã thu thập (dùng để test và để gộp nhiều lần chạy).</summary>
    SearchEvalReport BuildReport(IReadOnlyList<SearchEvalQueryResult> results);
}

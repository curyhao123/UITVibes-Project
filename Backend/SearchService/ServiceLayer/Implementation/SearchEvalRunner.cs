using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace SearchService.ServiceLayer.Implementation;

/// <summary>
/// Tính Recall@5/10, MRR và độ trễ của bộ truy vấn đánh giá.
/// Tách khỏi <see cref="ISearchService"/> để có thể chạy offline (script/tool)
/// mà không cần gọi HTTP.
///
/// Quy ước: kết quả trả về từ search là các *đoạn* (chunk). Bài đúng được tính
/// là "hit" nếu có ít nhất một đoạn của bài đó nằm trong top-K. Vì vậy phải khử
/// trùng theo bài trước khi cắt top-K, nếu không một bài dài chiếm nhiều slot và
/// làm Recall giảm.
/// </summary>
public class SearchEvalRunner : ISearchEvalRunner
{
    private readonly ISearchService _searchService;

    public SearchEvalRunner(ISearchService searchService)
    {
        _searchService = searchService;
    }

    public async Task<SearchEvalReport> RunAsync(
        IReadOnlyList<SearchEvalQuery> queries,
        Guid userId,
        int limit = 10,
        CancellationToken ct = default)
    {
        if (queries.Count == 0)
            return new SearchEvalReport();

        var results = new List<SearchEvalQueryResult>(queries.Count);
        foreach (var query in queries)
        {
            ct.ThrowIfCancellationRequested();

            var result = await EvaluateOneAsync(query, userId, limit, ct);
            results.Add(result);
        }

        return BuildReport(results);
    }

    public SearchEvalReport BuildReport(IReadOnlyList<SearchEvalQueryResult> results)
    {
        var report = new SearchEvalReport
        {
            TotalQueries = results.Count,
            FallbackCount = results.Count(r => r.UsedFallback),
            // Chỉ câu có nhãn mới tính là "miss" — câu chưa gán nhãn không thể biết
            // đáp án đúng nên không phải là trượt.
            MissCount = results.Count(r => r.ExpectedTargetIds.Count > 0 && r.FirstRelevantRank == 0)
        };

        if (results.Count == 0) return report;

        // Chỉ câu đã gán nhãn mới tính vào mẫu số Recall — câu chưa gán nhãn thì
        // không biết đáp án đúng nên không thể chấm.
        var labelled = results.Where(r => r.ExpectedTargetIds.Count > 0).ToList();

        if (labelled.Count > 0)
        {
            report.RecallAt5 = labelled.Average(r => RecallAt(r, 5));
            report.RecallAt10 = labelled.Average(r => RecallAt(r, 10));
            report.Mrr = labelled.Average(r => r.FirstRelevantRank == 0 ? 0.0 : 1.0 / r.FirstRelevantRank);
        }

        var latencies = results.Select(r => (double)r.LatencyMs).OrderBy(x => x).ToList();
        report.P50LatencyMs = Percentile(latencies, 0.50);
        report.P95LatencyMs = Percentile(latencies, 0.95);
        report.P99LatencyMs = Percentile(latencies, 0.99);

        foreach (var group in labelled
                     .Where(r => !string.IsNullOrWhiteSpace(r.Category))
                     .GroupBy(r => r.Category!))
        {
            var list = group.ToList();
            report.ByCategory[group.Key] = new SearchEvalCategoryReport
            {
                TotalQueries = list.Count,
                RecallAt5 = list.Average(r => RecallAt(r, 5)),
                RecallAt10 = list.Average(r => RecallAt(r, 10)),
                Mrr = list.Average(r => r.FirstRelevantRank == 0 ? 0.0 : 1.0 / r.FirstRelevantRank)
            };
        }

        return report;
    }

    private async Task<SearchEvalQueryResult> EvaluateOneAsync(
        SearchEvalQuery query, Guid userId, int limit, CancellationToken ct)
    {
        var expected = query.ExpectedTargetIds.Distinct().ToList();

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        SearchResponse response;
        try
        {
            response = await _searchService.SearchAsync(
                userId,
                new SearchRequest { Query = query.Query, Limit = limit },
                ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new SearchEvalQueryResult
            {
                Query = query.Query,
                Category = query.Category,
                ExpectedTargetIds = expected,
                RetrievedTargetIds = [],
                FirstRelevantRank = 0,
                LatencyMs = (int)(System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds),
                UsedFallback = true
            };
        }
        var elapsedMs = (int)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

        // Khử trùng theo bài, giữ thứ tự xếp hạng.
        var retrieved = response.Items
            .Select(i => i.TargetId)
            .Distinct()
            .ToList();

        var firstRelevantRank = 0;
        for (var i = 0; i < retrieved.Count; i++)
        {
            if (expected.Contains(retrieved[i]))
            {
                firstRelevantRank = i + 1;
                break;
            }
        }

        return new SearchEvalQueryResult
        {
            Query = query.Query,
            Category = query.Category,
            RetrievedTargetIds = retrieved,
            ExpectedTargetIds = expected,
            FirstRelevantRank = firstRelevantRank,
            LatencyMs = elapsedMs,
            UsedFallback = response.IsFallback
        };
    }

    /// <summary>
    /// Recall@K = (số câu có ít nhất một bài đúng trong top-K) / (tổng số câu).
    /// Câu không có nhãn đúng nào bị loại khỏi mẫu số (không thể chấm).
    /// </summary>
    private static double RecallAt(SearchEvalQueryResult result, int k)
    {
        if (result.ExpectedTargetIds.Count == 0) return 0.0;

        var top = result.RetrievedTargetIds.Take(k);
        return top.Any(id => result.ExpectedTargetIds.Contains(id)) ? 1.0 : 0.0;
    }

    /// <summary>Percentile gần nhất (nearest-rank) trên mảng đã sắp xếp tăng dần.</summary>
    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0) return 0.0;

        var rank = (int)Math.Ceiling(percentile * sorted.Count);
        rank = Math.Clamp(rank, 1, sorted.Count);
        return sorted[rank - 1];
    }
}

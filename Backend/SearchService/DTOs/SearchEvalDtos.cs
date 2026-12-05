namespace SearchService.DTOs;

/// <summary>Một câu truy vấn trong bộ đánh giá, kèm nhãn bài viết đúng.</summary>
public class SearchEvalQuery
{
    /// <summary>Câu truy vấn tiếng Việt (có thể thiếu dấu, viết tắt).</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Danh sách Id bài viết được coi là đúng cho câu này.</summary>
    public List<Guid> ExpectedTargetIds { get; set; } = [];

    /// <summary>Nhóm chủ đề để báo cáo theo nhóm (ví dụ "lich-thi", "giao-duc").</summary>
    public string? Category { get; set; }
}

/// <summary>Kết quả đánh giá cho một câu truy vấn.</summary>
public class SearchEvalQueryResult
{
    public string Query { get; set; } = string.Empty;
    public string? Category { get; set; }

    /// <summary>Các Id bài trả về theo thứ tự xếp hạng (đã khử trùng theo bài).</summary>
    public List<Guid> RetrievedTargetIds { get; set; } = [];

    public List<Guid> ExpectedTargetIds { get; set; } = [];

    /// <summary>Vị trí (bắt đầu từ 1) của bài đúng đầu tiên; 0 nếu không có.</summary>
    public int FirstRelevantRank { get; set; }

    public int LatencyMs { get; set; }

    public bool UsedFallback { get; set; }
}

/// <summary>Tập hợp số liệu đánh giá tổng hợp.</summary>
public class SearchEvalReport
{
    public int TotalQueries { get; set; }

    public double RecallAt5 { get; set; }

    public double RecallAt10 { get; set; }

    /// <summary>Mean Reciprocal Rank — đo vị trí trung bình của bài đúng đầu tiên.</summary>
    public double Mrr { get; set; }

    public double P50LatencyMs { get; set; }

    public double P95LatencyMs { get; set; }

    public double P99LatencyMs { get; set; }

    public int FallbackCount { get; set; }

    /// <summary>Số câu không tìm thấy bài đúng nào trong top 10.</summary>
    public int MissCount { get; set; }

    public Dictionary<string, SearchEvalCategoryReport> ByCategory { get; set; } = [];
}

public class SearchEvalCategoryReport
{
    public int TotalQueries { get; set; }

    public double RecallAt5 { get; set; }

    public double RecallAt10 { get; set; }

    public double Mrr { get; set; }
}

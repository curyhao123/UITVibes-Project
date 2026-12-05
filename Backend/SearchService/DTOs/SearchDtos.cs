using SearchService.Enums;

namespace SearchService.DTOs;

public class SearchRequest
{
    public string Query { get; set; } = string.Empty;
    public ChunkTargetType? TargetType { get; set; }
    public int? Limit { get; set; }
}

public class SearchResultItemDto
{
    public Guid TargetId { get; set; }
    public ChunkTargetType TargetType { get; set; }
    public Guid AuthorId { get; set; }
    public string Content { get; set; } = string.Empty;
    public List<string> Hashtags { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public double Score { get; set; }
}

public class SearchResponse
{
    public IReadOnlyList<SearchResultItemDto> Items { get; set; } = [];
    public bool IsFallback { get; set; }
}

public class RankedChunkDto
{
    public Guid ChunkId { get; set; }
    public Guid TargetId { get; set; }
    public ChunkTargetType TargetType { get; set; }
    public int ChunkIndex { get; set; }
    public Guid AuthorId { get; set; }
    public string Content { get; set; } = string.Empty;
    public double Score { get; set; }
}

public class AskRetrievalResult
{
    public IReadOnlyList<RankedChunkDto> Chunks { get; set; } = [];
    public bool IsReranked { get; set; }
}

/// <summary>
/// Bộ lọc quyền xem áp dụng trong SQL.
/// <paramref name="PublicOnly"/> = true khi danh sách block không lấy được → chỉ cho xem nội dung Public.
/// </summary>
public record VisibilityFilter(
    Guid ViewerId,
    Guid[] FollowingIds,
    Guid[] BlockedUserIds,
    bool PublicOnly = false);

public record ChunkCandidate(
    Guid Id,
    Guid TargetId,
    ChunkTargetType TargetType,
    int ChunkIndex,
    Guid AuthorId,
    string Content,
    List<string> Hashtags,
    DateTime CreatedAt);

namespace PostService.DTOs;

/// <summary>
/// Ảnh đại diện + số like của một mục kết quả tìm kiếm (Post hoặc Reel).
///
/// SearchService chỉ lưu nội dung text (chunk) trong index nên không có ảnh.
/// Frontend gọi endpoint này để "hydrate" ảnh cho kết quả tìm kiếm ngữ nghĩa,
/// từ đó hiển thị đồng bộ dạng lưới với tab tìm kiếm thường.
/// </summary>
public class PostSearchPreviewDto
{
    public Guid Id { get; set; }

    /// <summary>1 = Post, 2 = Reel (khớp với ChunkTargetType của SearchService).</summary>
    public int TargetType { get; set; }

    /// <summary>Ảnh đại diện (ảnh đầu tiên của post, hoặc thumbnail của reel). Null nếu không có media.</summary>
    public string? ThumbnailUrl { get; set; }

    public int LikesCount { get; set; }
}

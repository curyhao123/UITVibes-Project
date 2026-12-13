using PostService.DTOs;
using PostService.Enums;
using PostService.Models;

namespace PostService.ServiceLayer.Interface;

public interface IPostService
{
    Task<PostDto> CreatePostAsync(Guid userId, CreatePostRequest request);
    Task<PostDto> GetPostByIdAsync(Guid postId, Guid? currentUserId = null);
    Task<List<PostDto>> GetUserPostsAsync(Guid userId, Guid? currentUserId = null, int skip = 0, int take = 20);
    Task<List<PostDto>> GetFeedAsync(Guid userId, int skip = 0, int take = 20);
    Task<List<PostDto>> GetForYouFeedAsync(Guid userId, int skip = 0, int take = 20, DateTime? asOf = null);

    /// <summary>
    /// Lấy ảnh đại diện + số like cho một danh sách id (Post hoặc Reel).
    /// Dùng để hydrate kết quả tìm kiếm ngữ nghĩa (SearchService chỉ lưu text).
    /// </summary>
    Task<List<PostSearchPreviewDto>> GetSearchPreviewsAsync(
        IReadOnlyList<Guid> postIds, IReadOnlyList<Guid> reelIds, Guid? currentUserId = null);
    Task<PostDto> UpdatePostAsync(Guid postId, Guid userId, UpdatePostRequest request);
    Task DeletePostAsync(Guid postId, Guid userId);
    Task<MediaUploadResponse> UploadMediaAsync(IFormFile file);

    // ===== LIKE FUNCTIONS =====
    Task<LikeResponse> LikePostAsync(Guid postId, Guid userId);
    Task UnlikePostAsync(Guid postId, Guid userId);
    Task<List<LikeDto>> GetPostLikesAsync(Guid postId, Guid? currentUserId = null, int skip = 0, int take = 50);
    Task<List<PostReportDto>> GetPostReportsAsync(int skip = 0, int take = 20, ReportStatus? status = null);
    Task<PostReportDto> CreatePostReportAsync(Guid userId, ReportPostRequest request);
    Task<PostReportDto> ResolvePostReportAsync(Guid reportId, string? adminNote = null);
    Task<PostReportDto> DismissPostReportAsync(Guid reportId, string? adminNote = null);

    Task<PostDto> ChangePostVisibilityAsync(Guid postId, Guid userId, PostVisibility postVisibility);
}
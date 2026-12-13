using UserService.DTOs;
using UserService.Enums;
using UserService.Models;

namespace UserService.ServiceLayer.Interface;

public interface IUserProfileService
{
    Task<UserProfileDto?> GetProfileByUserIdAsync(Guid currentUserId, Guid userId);
    Task<UserProfileDto?> GetProfileByDisplayNameAsync(string displayName);
    Task<List<UserProfileSummaryDto>> GetProfileSummariesAsync(IReadOnlyCollection<Guid> userIds);
    Task<UserProfileDto> CreateProfileAsync(Guid userId, string username);
    Task<UserProfileDto> UpdateProfileAsync(Guid userId, UpdateProfileRequest request);
    Task<UserProfileDto> UpdateAvatarAsync(Guid userId, string avatarUrl);
    Task<UserProfileDto> UpdateCoverImageAsync(Guid userId, string coverImageUrl);
    Task<UserProfileDto> UpdateBioAsync(Guid userId, string? bio);
    Task<UserProfileDto> DeleteAvatarAsync(Guid userId);
    Task<UserProfileDto> DeleteCoverImageAsync(Guid userId);
    Task DeleteProfileAsync(Guid userId);
    Task<List<SearchUserProfileDto>> SearchUserProfileAsync(string query, Guid? currentUserId = null);
    Task SaveRecentSearchAsync(Guid currentUserId, SearchUserProfileDto searchedUser);
    Task<List<SearchUserProfileDto>> GetRecentSearchesAsync(Guid currentUserId);
    Task RemoveRecentSearchAsync(Guid currentUserId, Guid targetUserId);
    Task<SetDisplayNameDto> UpdateDisplayNameAsync(Guid currentUserId, string displayName);
    Task<bool> IsDisplayNameAvailableAsync(string displayName);

    Task<List<UserProfileDto>> GetAllUserProfilesAsync(int skip = 0, int take = 20);
    Task<List<UserReportDto>> GetUserReportsAsync(int skip = 0, int take = 20, ReportStatus? status = null);
    Task<UserReportDto> CreateUserReportAsync(Guid userId, ReportUserRequest request);
    Task<UserReportDto> ResolveUserReportAsync(Guid reportId, string? adminNote = null);
    Task<UserReportDto> DismissUserReportAsync(Guid reportId, string? adminNote = null);
}
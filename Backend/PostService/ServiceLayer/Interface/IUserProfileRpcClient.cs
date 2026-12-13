using PostService.DTOs;

namespace PostService.ServiceLayer.Interface
{
    public interface IUserProfileRpcClient
    {
        Task<UserProfileRpcResponse?> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
        Task<UserProfileRpcResponse?> GetProfileAsync(string displayname, CancellationToken cancellationToken = default);

        /// <summary>Profiles keyed by user id; null when UserService fails or times out.</summary>
        Task<IReadOnlyDictionary<Guid, UserProfileSummaryDto>?> GetProfilesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);
    }
}

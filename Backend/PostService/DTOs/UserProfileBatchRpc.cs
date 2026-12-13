namespace PostService.DTOs;

public class UserProfileBatchRpcRequest
{
    public List<Guid> UserIds { get; set; } = [];
}

public class UserProfileBatchRpcResponse
{
    public bool IsSuccess { get; set; }
    public List<UserProfileSummaryDto> Profiles { get; set; } = [];
}

public class UserProfileSummaryDto
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string AvatarUrl { get; set; } = string.Empty;
    public bool IsBanned { get; set; }
}

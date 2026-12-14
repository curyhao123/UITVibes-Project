namespace PostService.DTOs;

public class UserAffinityRpcRequest
{
    public Guid UserId { get; set; }
}

public class AuthorAffinityDto
{
    public Guid AuthorId { get; set; }
    public double HashtagScore { get; set; }
    public double InteractionScore { get; set; }
}

public class UserAffinityRpcResponse
{
    public Guid UserId { get; set; }
    public bool Found { get; set; }
    public List<AuthorAffinityDto> Authors { get; set; } = new();
}

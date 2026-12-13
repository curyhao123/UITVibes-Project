namespace SearchService.DTOs;

public class ForYouCandidatesRpcRequest
{
    public Guid UserId { get; set; }
    public List<ForYouSeedPost> Seeds { get; set; } = [];
    public Guid[] FollowingIds { get; set; } = [];
    public Guid[] BlockedUserIds { get; set; } = [];
    public DateTime Since { get; set; }
    public int Limit { get; set; } = 200;
}

public class ForYouSeedPost
{
    public Guid PostId { get; set; }
    public double Weight { get; set; }
}

public class ForYouCandidatesRpcResponse
{
    public List<ForYouCandidate> Candidates { get; set; } = [];
}

public class ForYouCandidate
{
    public Guid PostId { get; set; }
    public double Similarity { get; set; }
}

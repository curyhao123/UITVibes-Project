namespace PostService.ServiceLayer.Implementation;

/// <summary>
/// Hacker News style score: engagement decays with age so fresh, active posts rise first.
/// </summary>
public static class ForYouRanker
{
    public const int CandidateLimit = 500;
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);
    private const double Gravity = 1.5;

    public static double Score(int likesCount, int commentsCount, DateTime createdAt, DateTime now)
    {
        var ageHours = Math.Max((now - createdAt).TotalHours, 0);
        return (likesCount + 2.0 * commentsCount + 1) / Math.Pow(ageHours + 2, Gravity);
    }
}

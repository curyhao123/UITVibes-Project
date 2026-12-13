using PostService.Configurations;

namespace PostService.ServiceLayer.Implementation;

/// <summary>
/// Hacker News style score: engagement decays with age so fresh, active posts rise first.
/// Personalization multiplies it by exp(affinity), then the order is diversified.
/// </summary>
public static class ForYouRanker
{
    public const int CandidateLimit = 500;
    public const int SemanticCandidateLimit = 200;
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);
    private const double Gravity = 1.5;

    public static readonly TimeSpan ProfileWindow = TimeSpan.FromDays(60);
    public const int ProfileInteractionLimit = 300;
    private const double ProfileHalfLifeDays = 14;

    public const double LikeWeight = 1;
    public const double CommentWeight = 3;
    public const double BookmarkWeight = 4;
    public const double RepostWeight = 4;

    // Views are frequent, so they get their own limit instead of crowding explicit interactions out.
    public const int ProfileViewLimit = 100;
    public const int MinDwellMs = 3_000;
    private const int FullDwellMs = 30_000;
    public const double MaxDwellWeight = 1;

    public const int PageSize = 20;
    public const int MaxPostsPerAuthorPerPage = 2;
    // Every 4th slot comes from the unpersonalized order so the feed keeps surfacing new interests.
    private const int ExplorationEvery = 4;

    public static double Score(int likesCount, int commentsCount, DateTime createdAt, DateTime now)
    {
        var ageHours = Math.Max((now - createdAt).TotalHours, 0);
        return (likesCount + 2.0 * commentsCount + 1) / Math.Pow(ageHours + 2, Gravity);
    }

    public static double DwellWeight(int dwellMs) =>
        dwellMs < MinDwellMs ? 0 : MaxDwellWeight * Math.Min(dwellMs, FullDwellMs) / FullDwellMs;

    public static double InteractionDecay(DateTime interactedAt, DateTime now)
    {
        var ageDays = Math.Max((now - interactedAt).TotalDays, 0);
        return Math.Pow(0.5, ageDays / ProfileHalfLifeDays);
    }

    public static double Personalize(
        double baseScore,
        Guid authorId,
        IEnumerable<Guid> hashtagIds,
        bool isFollowed,
        double semanticSimilarity,
        ForYouProfile profile,
        ForYouOptions options)
    {
        var authorAffinity = profile.AuthorAffinity.GetValueOrDefault(authorId);
        var hashtagAffinity = hashtagIds.Sum(id => profile.HashtagAffinity.GetValueOrDefault(id));
        var boost = options.AuthorWeight * Math.Log(1 + authorAffinity)
                  + options.HashtagWeight * Math.Log(1 + hashtagAffinity)
                  + (isFollowed ? options.FollowWeight : 0)
                  + options.SemanticWeight * Math.Max(semanticSimilarity, 0);
        // Exponential so a strong interest can outweigh a few days of age decay, which (1 + boost) never could.
        return baseScore * Math.Exp(boost);
    }

    /// <summary>
    /// Interleaves the personalized and unpersonalized orders and caps posts per author on each page.
    /// Both lists hold the same ids; when no candidate fits the cap the next personalized id is used.
    /// </summary>
    public static List<Guid> Diversify(
        IReadOnlyList<Guid> personalized,
        IReadOnlyList<Guid> exploration,
        IReadOnlyDictionary<Guid, Guid> authorByPost)
    {
        var result = new List<Guid>(personalized.Count);
        var used = new HashSet<Guid>();
        var pageAuthorCounts = new Dictionary<Guid, int>();

        while (result.Count < personalized.Count)
        {
            if (result.Count % PageSize == 0)
                pageAuthorCounts.Clear();

            var preferExploration = result.Count % ExplorationEvery == ExplorationEvery - 1;
            var (first, second) = preferExploration ? (exploration, personalized) : (personalized, exploration);

            var next = FirstFitting(first, used, pageAuthorCounts, authorByPost)
                    ?? FirstFitting(second, used, pageAuthorCounts, authorByPost)
                    ?? personalized.First(id => !used.Contains(id));

            used.Add(next);
            result.Add(next);
            var author = authorByPost[next];
            pageAuthorCounts[author] = pageAuthorCounts.GetValueOrDefault(author) + 1;
        }

        return result;
    }

    private static Guid? FirstFitting(
        IReadOnlyList<Guid> ids,
        HashSet<Guid> used,
        Dictionary<Guid, int> pageAuthorCounts,
        IReadOnlyDictionary<Guid, Guid> authorByPost)
    {
        foreach (var id in ids)
        {
            if (!used.Contains(id) && pageAuthorCounts.GetValueOrDefault(authorByPost[id]) < MaxPostsPerAuthorPerPage)
                return id;
        }
        return null;
    }
}

public sealed record ForYouProfile(
    IReadOnlyDictionary<Guid, double> AuthorAffinity,
    IReadOnlyDictionary<Guid, double> HashtagAffinity,
    IReadOnlyDictionary<Guid, double> PostWeights)
{
    public static readonly ForYouProfile Empty = new(
        new Dictionary<Guid, double>(), new Dictionary<Guid, double>(), new Dictionary<Guid, double>());
}

namespace PostService.DTOs;

/// <summary>
/// Sở thích của một người dùng suy ra từ tương tác gần đây: điểm theo tác giả, theo hashtag
/// và trọng số từng bài (dùng làm seed cho tìm kiếm ngữ nghĩa).
/// </summary>
public sealed record ForYouProfile(
    IReadOnlyDictionary<Guid, double> AuthorAffinity,
    IReadOnlyDictionary<Guid, double> HashtagAffinity,
    IReadOnlyDictionary<Guid, double> PostWeights)
{
    public static readonly ForYouProfile Empty = new(
        new Dictionary<Guid, double>(), new Dictionary<Guid, double>(), new Dictionary<Guid, double>());
}

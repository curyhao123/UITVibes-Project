namespace UserService.DTOs
{
    /// <summary>
    /// Một người được gợi ý theo dõi, kèm lý do để UI hiển thị ("3 bạn chung", "Quan tâm chủ đề giống bạn").
    /// </summary>
    public class SuggestedUserDto
    {
        public Guid UserId { get; set; }
        public string? DisplayName { get; set; }
        public string? AvatarUrl { get; set; }
        public string? Bio { get; set; }
        public int FollowersCount { get; set; }
        public int MutualCount { get; set; }
        public bool IsFollowing { get; set; }
        public string Reason { get; set; } = SuggestedReason.Popular;
    }

    public static class SuggestedReason
    {
        public const string Mutual = "Mutual";
        public const string Affinity = "Affinity";
        public const string Popular = "Popular";
    }
}

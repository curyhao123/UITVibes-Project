using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Models;

namespace Test.SearchService;

/// <summary>
/// Kiểm tra điều kiện SQL lọc quyền xem mà repository dùng cho cả 3 loại tìm kiếm.
/// </summary>
public class PostChunkVisibilitySqlTests
{
    private static Guid Viewer => Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static Guid Followed => Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static Guid Blocked => Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void VisibilityClause_PublicOnly_AllowsOnlyPublicVisibility()
    {
        var clause = BuildClause(new VisibilityFilter(Viewer, [Followed], [Blocked], PublicOnly: true));

        Assert.Equal("c.visibility = 0", clause);
        Assert.DoesNotContain("@followingIds", clause);
        Assert.DoesNotContain("@blockedIds", clause);
    }

    [Fact]
    public void VisibilityClause_Normal_CoversPublicAndFollowersAndBlocks()
    {
        var clause = BuildClause(new VisibilityFilter(Viewer, [Followed], [Blocked]));

        Assert.Contains("c.visibility = 0", clause);
        Assert.Contains("c.visibility = 1", clause);
        Assert.Contains("c.author_id = @viewerId", clause);
        Assert.Contains("@followingIds @> ARRAY[c.author_id]", clause);
        Assert.Contains("NOT (c.author_id = ANY(@blockedIds))", clause);
    }

    [Fact]
    public void VisibilityClause_PrivateVisibility_NeverMatches()
    {
        var clause = BuildClause(new VisibilityFilter(Viewer, [Followed], [Blocked]));

        // visibility = 2 (Private) không xuất hiện trong điều kiện → không ai thấy.
        Assert.DoesNotContain("c.visibility = 2", clause);
    }

    private static string BuildClause(VisibilityFilter filter) =>
        typeof(global::SearchService.ServiceLayer.Implementation.PostChunkRepository)
            .GetMethod("VisibilityClause", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { filter }) as string
            ?? string.Empty;
}

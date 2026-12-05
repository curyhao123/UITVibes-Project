namespace SearchService.Configurations;

/// <summary>
/// Cấu hình JWT dùng để xác thực danh tính admin tại chính SearchService.
/// Bind từ section "Jwt" trong config (AppHost inject <c>Jwt__Key</c>).
/// </summary>
public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Key { get; set; } = string.Empty;

    public string Issuer { get; set; } = "UITVibes.AuthService";

    public string Audience { get; set; } = "UITVibes.Client";
}

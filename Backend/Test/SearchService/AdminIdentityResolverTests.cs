using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SearchService.Configurations;
using SearchService.ServiceLayer.Implementation;

namespace Test.SearchService;

public class AdminIdentityResolverTests
{
    private const string Secret = "uitvibes-test-signing-key-which-is-long-enough-1234567890";

    [Fact]
    public void GetAdminId_ValidAdminToken_ReturnsUserId()
    {
        var adminId = Guid.NewGuid();
        var resolver = CreateResolver();
        var context = BuildContext(BearerToken(adminId, "Admin"));

        Assert.Equal(adminId, resolver.GetAdminId(context));
    }

    [Fact]
    public void GetAdminId_NonAdminToken_ReturnsNull()
    {
        var resolver = CreateResolver();
        var context = BuildContext(BearerToken(Guid.NewGuid(), "User"));

        Assert.Null(resolver.GetAdminId(context));
    }

    [Fact]
    public void GetAdminId_TokenWithWrongSignature_ReturnsNull()
    {
        var resolver = CreateResolver();
        var context = BuildContext(BearerToken(Guid.NewGuid(), "Admin", "another-secret-key-that-is-long-enough-0987654321"));

        Assert.Null(resolver.GetAdminId(context));
    }

    [Fact]
    public void GetAdminId_ExpiredToken_ReturnsNull()
    {
        var resolver = CreateResolver();
        var context = BuildContext(BearerToken(Guid.NewGuid(), "Admin", Secret, expiresIn: TimeSpan.FromMinutes(-5)));

        Assert.Null(resolver.GetAdminId(context));
    }

    [Fact]
    public void GetAdminId_NoToken_ReturnsNull()
    {
        var resolver = CreateResolver();
        var context = BuildContext(null);

        Assert.Null(resolver.GetAdminId(context));
    }

    [Fact]
    public void GetAdminId_WithoutJwtKey_FallsBackToGatewayHeaders()
    {
        var resolver = new AdminIdentityResolver(
            Options.Create(new JwtOptions { Key = string.Empty }),
            NullLogger<AdminIdentityResolver>.Instance);

        var adminId = Guid.NewGuid();
        var context = new DefaultHttpContext();
        context.Request.Headers["X-User-Id"] = adminId.ToString();
        context.Request.Headers["X-User-Role"] = "Admin";

        Assert.Equal(adminId, resolver.GetAdminId(context));
    }

    private static AdminIdentityResolver CreateResolver() =>
        new(Options.Create(new JwtOptions
        {
            Key = Secret,
            Issuer = "UITVibes.AuthService",
            Audience = "UITVibes.Client"
        }), NullLogger<AdminIdentityResolver>.Instance);

    private static DefaultHttpContext BuildContext(string? authorization) =>
        new()
        {
            Request =
            {
                Headers =
                {
                    ["Authorization"] = authorization
                }
            }
        };

    private static string BearerToken(
        Guid userId, string role, string secret = Secret, TimeSpan? expiresIn = null)
    {
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer: "UITVibes.AuthService",
            audience: "UITVibes.Client",
            claims:
            [
                new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString()),
                new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role)
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-60),
            expires: DateTime.UtcNow.Add(expiresIn ?? TimeSpan.FromMinutes(30)),
            signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                    System.Text.Encoding.UTF8.GetBytes(secret)),
                Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256));

        return "Bearer " + new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
    }
}

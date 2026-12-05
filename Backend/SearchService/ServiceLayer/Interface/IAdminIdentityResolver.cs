namespace SearchService.ServiceLayer.Interface;

public interface IAdminIdentityResolver
{
    /// <summary>Trả về id admin khi request mang JWT hợp lệ có role Admin; null nếu không.</summary>
    Guid? GetAdminId(HttpContext httpContext);
}

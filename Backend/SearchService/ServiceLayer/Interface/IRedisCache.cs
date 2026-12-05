namespace SearchService.ServiceLayer.Interface;

/// <summary>Cache Redis cho danh sách follow/block (danh sách ID) và cache câu hỏi/trả lời (chuỗi).</summary>
public interface IRedisCache
{
    Task<Guid[]?> GetAsync(string key, CancellationToken ct = default);

    Task SetAsync(string key, Guid[] value, CancellationToken ct = default);

    Task<string?> GetStringAsync(string key, CancellationToken ct = default);

    Task SetStringAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default);
}

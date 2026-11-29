namespace SearchService.Messaging.Interface;

public interface IRpcCaller
{
    /// <summary>Trả null khi hết thời gian chờ; lỗi kết nối hoặc JSON sai thì ném exception.</summary>
    Task<TResponse?> CallAsync<TResponse>(string queue, object request, TimeSpan timeout, CancellationToken ct = default)
        where TResponse : class;
}

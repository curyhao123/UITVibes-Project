using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SearchService.Messaging.Interface;

namespace SearchService.Messaging.Implementation;

public class RpcCaller : IRpcCaller
{
    private readonly Func<IConnection> _connectionProvider;
    private readonly ILogger<RpcCaller> _logger;

    // Lấy connection lazy: RabbitMQ chết lúc resolve DI cũng không làm hỏng request.
    public RpcCaller(Func<IConnection> connectionProvider, ILogger<RpcCaller> logger)
    {
        _connectionProvider = connectionProvider;
        _logger = logger;
    }

    public async Task<TResponse?> CallAsync<TResponse>(
        string queue, object request, TimeSpan timeout, CancellationToken ct = default) where TResponse : class
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        try
        {
            var connection = await Task.Run(_connectionProvider, cts.Token).WaitAsync(cts.Token);
            // Connection dùng chung cho cả service nên không đóng; chỉ đóng channel.
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cts.Token);

            await channel.QueueDeclareAsync(queue, durable: false, exclusive: false, autoDelete: false,
                arguments: null, cancellationToken: cts.Token);
            var replyQueue = await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true,
                autoDelete: true, arguments: null, cancellationToken: cts.Token);

            var correlationId = Guid.NewGuid().ToString();
            var tcs = new TaskCompletionSource<TResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) =>
            {
                if (ea.BasicProperties?.CorrelationId != correlationId)
                    return Task.CompletedTask;

                try
                {
                    tcs.TrySetResult(JsonSerializer.Deserialize<TResponse>(Encoding.UTF8.GetString(ea.Body.ToArray())));
                }
                catch (JsonException ex)
                {
                    tcs.TrySetException(ex);
                }
                return Task.CompletedTask;
            };
            await channel.BasicConsumeAsync(replyQueue.QueueName, autoAck: true, consumer: consumer,
                cancellationToken: cts.Token);

            var props = new BasicProperties { CorrelationId = correlationId, ReplyTo = replyQueue.QueueName };
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request));
            await channel.BasicPublishAsync(string.Empty, queue, false, props, body, cts.Token);

            return await tcs.Task.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("RPC {Queue} timed out after {Timeout}s", queue, timeout.TotalSeconds);
            return null;
        }
    }
}

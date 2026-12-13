using System.Text;
using System.Text.Json;
using PostService.DTOs;
using PostService.ServiceLayer.Interface;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PostService.ServiceLayer.Implementation;

public class UserBlockRpcClient : IUserBlockRpcClient
{
    private const string QueueName = "user.block.list.get";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private readonly IConnectionFactory _connectionFactory;
    private readonly ILogger<UserBlockRpcClient> _logger;

    public UserBlockRpcClient(IConnectionFactory connectionFactory, ILogger<UserBlockRpcClient> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<List<Guid>?> GetBlockRelatedUserIdsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: QueueName,
                durable: false,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken);

            var replyQueue = await channel.QueueDeclareAsync(
                queue: string.Empty,
                durable: false,
                exclusive: true,
                autoDelete: true,
                arguments: null,
                cancellationToken: cancellationToken);

            var correlationId = Guid.NewGuid().ToString();
            var tcs = new TaskCompletionSource<List<Guid>?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) =>
            {
                if (ea.BasicProperties?.CorrelationId == correlationId)
                {
                    try
                    {
                        var response = JsonSerializer.Deserialize<BlockListRpcResponse>(Encoding.UTF8.GetString(ea.Body.ToArray()));
                        tcs.TrySetResult(response is { IsSuccess: true } ? response.UserIds : null);
                    }
                    catch (JsonException)
                    {
                        tcs.TrySetResult(null);
                    }
                }
                return Task.CompletedTask;
            };

            await channel.BasicConsumeAsync(
                queue: replyQueue.QueueName,
                autoAck: true,
                consumer: consumer,
                cancellationToken: cancellationToken);

            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new BlockListRpcRequest { UserId = userId }));
            var properties = new BasicProperties { CorrelationId = correlationId, ReplyTo = replyQueue.QueueName };

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: QueueName,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(Timeout, cancellationToken));
            if (completed != tcs.Task)
            {
                _logger.LogWarning("Block list RPC timeout for user {UserId}", userId);
                return null;
            }

            var ids = await tcs.Task;
            if (ids is null)
                _logger.LogWarning("Block list RPC returned an error for user {UserId}", userId);
            return ids;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Block list RPC failed for user {UserId}", userId);
            return null;
        }
    }
}

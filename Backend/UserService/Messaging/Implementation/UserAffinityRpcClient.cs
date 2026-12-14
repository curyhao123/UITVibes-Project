using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;
using UserService.DTOs;
using UserService.Messaging.Interface;

namespace UserService.Messaging.Implementation
{
    public class UserAffinityRpcClient : IUserAffinityRpcClient
    {
        private const string QueueName = "user.affinity.get";
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
        private readonly IConnectionFactory _connectionFactory;
        private readonly ILogger<UserAffinityRpcClient> _logger;

        public UserAffinityRpcClient(IConnectionFactory connectionFactory, ILogger<UserAffinityRpcClient> logger)
        {
            _connectionFactory = connectionFactory;
            _logger = logger;
        }

        public async Task<UserAffinityRpcResponse?> GetAffinityAsync(Guid userId, CancellationToken cancellationToken = default)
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
                var tcs = new TaskCompletionSource<UserAffinityRpcResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, ea) =>
                {
                    if (ea.BasicProperties?.CorrelationId == correlationId)
                    {
                        var payload = Encoding.UTF8.GetString(ea.Body.ToArray());
                        var response = JsonSerializer.Deserialize<UserAffinityRpcResponse>(payload,
                            new JsonSerializerOptions(JsonSerializerDefaults.Web));
                        tcs.TrySetResult(response);
                    }

                    await Task.CompletedTask;
                };

                await channel.BasicConsumeAsync(
                    queue: replyQueue.QueueName,
                    autoAck: true,
                    consumer: consumer,
                    cancellationToken: cancellationToken);

                var request = new UserAffinityRpcRequest { UserId = userId };
                var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));

                var properties = new BasicProperties
                {
                    CorrelationId = correlationId,
                    ReplyTo = replyQueue.QueueName
                };

                await channel.BasicPublishAsync(
                    exchange: string.Empty,
                    routingKey: QueueName,
                    mandatory: false,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: cancellationToken);

                var timeout = Task.Delay(Timeout, cancellationToken);
                var completed = await Task.WhenAny(tcs.Task, timeout);
                if (completed != tcs.Task)
                {
                    _logger.LogWarning("User affinity RPC timeout for user {UserId}", userId);
                    return null;
                }

                return await tcs.Task;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Gợi ý bạn bè vẫn phải chạy được khi PostService/RabbitMQ lỗi → rơi về xếp hạng mặc định.
                _logger.LogWarning(ex, "User affinity RPC failed for user {UserId}", userId);
                return null;
            }
        }
    }
}

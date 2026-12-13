using PostService.DTOs;
using PostService.ServiceLayer.Interface;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;

namespace PostService.ServiceLayer.Implementation
{
    public class UserProfileRpcClient : IUserProfileRpcClient
    {
        private const string QueueName = "user.profile.get";
        private const string BatchQueueName = "user.profile.batch.get";
        private static readonly TimeSpan BatchTimeout = TimeSpan.FromSeconds(3);
        private readonly IConnectionFactory _connectionFactory;
        private readonly ILogger<UserProfileRpcClient> _logger;

        public UserProfileRpcClient(IConnectionFactory connectionFactory, ILogger<UserProfileRpcClient> logger)
        {
            _connectionFactory = connectionFactory;
            _logger = logger;
        }
        public async Task<UserProfileRpcResponse?> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default)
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
            var tcs = new TaskCompletionSource<UserProfileRpcResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += async (_, ea) =>
            {
                if (ea.BasicProperties?.CorrelationId == correlationId)
                {
                    var payload = Encoding.UTF8.GetString(ea.Body.ToArray());
                    var response = JsonSerializer.Deserialize<UserProfileRpcResponse>(payload);
                    tcs.TrySetResult(response);
                }

                await Task.CompletedTask;
            };

            await channel.BasicConsumeAsync(
                queue: replyQueue.QueueName,
                autoAck: true,
                consumer: consumer,
                cancellationToken: cancellationToken);

            var request = new UserProfileRpcRequest { UserId = userId };
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request));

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

            var timeout = Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            var completed = await Task.WhenAny(tcs.Task, timeout);
            if (completed != tcs.Task)
            {
                _logger.LogWarning("User profile RPC timeout for user {UserId}", userId);
                return null;
            }

            return await tcs.Task;
        }

        public async Task<UserProfileRpcResponse?> GetProfileAsync(string displayname, CancellationToken cancellationToken = default)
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
            var tcs = new TaskCompletionSource<UserProfileRpcResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += async (_, ea) =>
            {
                if (ea.BasicProperties?.CorrelationId == correlationId)
                {
                    var payload = Encoding.UTF8.GetString(ea.Body.ToArray());
                    var response = JsonSerializer.Deserialize<UserProfileRpcResponse>(payload);
                    tcs.TrySetResult(response);
                }

                await Task.CompletedTask;
            };

            await channel.BasicConsumeAsync(
                queue: replyQueue.QueueName,
                autoAck: true,
                consumer: consumer,
                cancellationToken: cancellationToken);

            var request = new UserProfileRpcRequest { DisplayName = displayname };
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request));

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

            var timeout = Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            var completed = await Task.WhenAny(tcs.Task, timeout);
            if (completed != tcs.Task)
            {
                _logger.LogWarning("User profile RPC timeout for displayname {DisplayName}", displayname);
                return null;
            }

            return await tcs.Task;
        }

        public async Task<IReadOnlyDictionary<Guid, UserProfileSummaryDto>?> GetProfilesAsync(
            IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            if (userIds.Count == 0)
                return new Dictionary<Guid, UserProfileSummaryDto>();

            try
            {
                await using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

                await channel.QueueDeclareAsync(BatchQueueName, durable: false, exclusive: false, autoDelete: false,
                    arguments: null, cancellationToken: cancellationToken);
                var replyQueue = await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true,
                    arguments: null, cancellationToken: cancellationToken);

                var correlationId = Guid.NewGuid().ToString();
                var tcs = new TaskCompletionSource<UserProfileBatchRpcResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) =>
                {
                    if (ea.BasicProperties?.CorrelationId == correlationId)
                    {
                        try
                        {
                            tcs.TrySetResult(JsonSerializer.Deserialize<UserProfileBatchRpcResponse>(Encoding.UTF8.GetString(ea.Body.ToArray())));
                        }
                        catch (JsonException)
                        {
                            tcs.TrySetResult(null);
                        }
                    }
                    return Task.CompletedTask;
                };
                await channel.BasicConsumeAsync(replyQueue.QueueName, autoAck: true, consumer: consumer, cancellationToken: cancellationToken);

                var properties = new BasicProperties { CorrelationId = correlationId, ReplyTo = replyQueue.QueueName };
                var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new UserProfileBatchRpcRequest { UserIds = userIds.Distinct().ToList() }));
                await channel.BasicPublishAsync(string.Empty, BatchQueueName, false, properties, body, cancellationToken);

                var completed = await Task.WhenAny(tcs.Task, Task.Delay(BatchTimeout, cancellationToken));
                if (completed != tcs.Task)
                {
                    _logger.LogWarning("Profile batch RPC timed out for {Count} users", userIds.Count);
                    return null;
                }

                var response = await tcs.Task;
                if (response is not { IsSuccess: true })
                    return null;

                return response.Profiles
                    .GroupBy(p => p.UserId)
                    .ToDictionary(g => g.Key, g => g.First());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Profile batch RPC failed for {Count} users", userIds.Count);
                return null;
            }
        }
    }
}

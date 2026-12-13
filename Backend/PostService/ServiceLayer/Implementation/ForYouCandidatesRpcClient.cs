using System.Text;
using System.Text.Json;
using PostService.DTOs;
using PostService.ServiceLayer.Interface;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PostService.ServiceLayer.Implementation;

public class ForYouCandidatesRpcClient : IForYouCandidatesRpcClient
{
    private const string QueueName = "search.foryou.candidates";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private readonly IConnectionFactory _connectionFactory;
    private readonly ILogger<ForYouCandidatesRpcClient> _logger;

    public ForYouCandidatesRpcClient(IConnectionFactory connectionFactory, ILogger<ForYouCandidatesRpcClient> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<Guid, double>?> GetCandidatesAsync(
        ForYouCandidatesRpcRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(QueueName, durable: false, exclusive: false, autoDelete: false,
                arguments: null, cancellationToken: cancellationToken);
            var replyQueue = await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true,
                arguments: null, cancellationToken: cancellationToken);

            var correlationId = Guid.NewGuid().ToString();
            var tcs = new TaskCompletionSource<ForYouCandidatesRpcResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) =>
            {
                if (ea.BasicProperties?.CorrelationId == correlationId)
                {
                    try
                    {
                        tcs.TrySetResult(JsonSerializer.Deserialize<ForYouCandidatesRpcResponse>(Encoding.UTF8.GetString(ea.Body.ToArray())));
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
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request));
            await channel.BasicPublishAsync(string.Empty, QueueName, false, properties, body, cancellationToken);

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(Timeout, cancellationToken));
            if (completed != tcs.Task)
            {
                _logger.LogWarning("For You candidates RPC timed out for user {UserId}", request.UserId);
                return null;
            }

            var response = await tcs.Task;
            return response?.Candidates
                .GroupBy(c => c.PostId)
                .ToDictionary(g => g.Key, g => g.Max(c => c.Similarity));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "For You candidates RPC failed for user {UserId}", request.UserId);
            return null;
        }
    }
}

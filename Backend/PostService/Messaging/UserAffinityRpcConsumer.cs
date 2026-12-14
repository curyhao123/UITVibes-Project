using System.Text;
using System.Text.Json;
using PostService.DTOs;
using PostService.ServiceLayer.Interface;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PostService.Messaging;

public class UserAffinityRpcConsumer : BackgroundService
{
    private const string QueueName = "user.affinity.get";

    /// <summary>Khoảng nghỉ giữa các lần thử kết nối lại khi RabbitMQ chưa sẵn sàng.</summary>
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly ILogger<UserAffinityRpcConsumer> _logger;
    private readonly IServiceProvider _serviceProvider;
    private IConnection? _connection;
    private IChannel? _channel;

    public UserAffinityRpcConsumer(
        ILogger<UserAffinityRpcConsumer> logger,
        IServiceProvider serviceProvider)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Vòng lặp reconnect: exception không xử lý trong BackgroundService sẽ dừng cả host.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to consume queue '{Queue}'. Retrying in {Delay}s.",
                    QueueName, ReconnectDelay.TotalSeconds);

                await CleanupChannelAsync();

                try
                {
                    await Task.Delay(ReconnectDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        _logger.LogInformation("UserAffinityRpcConsumer stopped.");
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var connectionFactory = scope.ServiceProvider.GetRequiredService<IConnectionFactory>();

        _connection = await connectionFactory.CreateConnectionAsync(stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await _channel.QueueDeclareAsync(
            queue: QueueName,
            durable: false,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await _channel.BasicQosAsync(0, 1, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            var response = new UserAffinityRpcResponse { Found = false };

            try
            {
                var payload = Encoding.UTF8.GetString(ea.Body.ToArray());
                var request = JsonSerializer.Deserialize<UserAffinityRpcRequest>(payload,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));

                if (request != null && request.UserId != Guid.Empty)
                {
                    using var serviceScope = _serviceProvider.CreateScope();
                    var affinityService = serviceScope.ServiceProvider.GetRequiredService<IUserAffinityService>();

                    response = await affinityService.GetAffinityAsync(request.UserId, DateTime.UtcNow, stoppingToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing UserAffinity RPC request");
                response = new UserAffinityRpcResponse { Found = false };
            }

            var replyTo = ea.BasicProperties?.ReplyTo;
            if (!string.IsNullOrEmpty(replyTo))
            {
                var replyProps = new BasicProperties
                {
                    CorrelationId = ea.BasicProperties?.CorrelationId
                };

                var replyBody = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                await _channel.BasicPublishAsync(
                    exchange: string.Empty,
                    routingKey: replyTo,
                    mandatory: false,
                    basicProperties: replyProps,
                    body: replyBody,
                    cancellationToken: stoppingToken);
            }

            await _channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
        };

        await _channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("UserAffinityRpcConsumer started on queue '{Queue}'", QueueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task CleanupChannelAsync()
    {
        try
        {
            if (_channel != null)
            {
                await _channel.CloseAsync();
                await _channel.DisposeAsync();
            }

            if (_connection != null)
            {
                await _connection.CloseAsync();
                await _connection.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            // Dọn dẹp là best-effort — không được để lỗi ở đây chặn vòng reconnect.
            _logger.LogWarning(ex, "Error while cleaning up RabbitMQ connection for queue '{Queue}'.", QueueName);
        }
        finally
        {
            _channel = null;
            _connection = null;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await CleanupChannelAsync();

        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}

using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SearchService.ServiceLayer.Interface;

namespace SearchService.Messaging;

/// <summary>
/// Xoá đoạn đã index của tài khoản bị ban (queue "user.banned.search").
/// Queue riêng vì RabbitMQ chia message ngẫu nhiên khi nhiều consumer đọc chung một queue.
/// </summary>
public class UserBannedConsumer : BackgroundService
{
    public const string QueueName = "user.banned.search";

    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<UserBannedConsumer> _logger;
    private IConnection? _connection;
    private IChannel? _channel;

    public UserBannedConsumer(IServiceProvider serviceProvider, ILogger<UserBannedConsumer> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
                _logger.LogError(ex, "Failed to consume {Queue}. Retrying in {Delay}s.", QueueName, ReconnectDelay.TotalSeconds);
                await CleanupAsync();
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
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var connectionFactory = scope.ServiceProvider.GetRequiredService<IConnectionFactory>();

        _connection = await connectionFactory.CreateConnectionAsync(stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await _channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            arguments: null, cancellationToken: stoppingToken);
        await _channel.BasicQosAsync(0, 1, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, ea) => HandleAsync(_channel, ea, stoppingToken);
        await _channel.BasicConsumeAsync(QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

        _logger.LogInformation("UserBannedConsumer started on {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken ct)
    {
        UserBannedSearchEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<UserBannedSearchEvent>(Encoding.UTF8.GetString(ea.Body.ToArray()));
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Invalid user.banned message. Dropping.");
            await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            return;
        }

        if (evt is null || evt.UserId == Guid.Empty)
        {
            await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            return;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IPostChunkRepository>();
            var removed = await repository.RemoveByAuthorAsync(evt.UserId, ct);
            _logger.LogInformation(
                "Removed {Count} chunks of banned user {UserId} (isBanned={IsBanned})",
                removed, evt.UserId, evt.IsBanned);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to purge chunks for banned user {UserId}", evt.UserId);
        }

        await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
    }

    private async Task CleanupAsync()
    {
        try
        {
            if (_channel != null) await _channel.DisposeAsync();
            if (_connection != null) await _connection.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while cleaning up {Queue} connection", QueueName);
        }
        finally
        {
            _channel = null;
            _connection = null;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await CleanupAsync();
        await base.StopAsync(cancellationToken);
    }
}

public class UserBannedSearchEvent
{
    public Guid UserId { get; set; }
    public bool IsBanned { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

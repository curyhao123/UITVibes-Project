using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SearchService.DTOs;
using SearchService.ServiceLayer.Interface;

namespace SearchService.Messaging;

/// <summary>RPC "search.foryou.candidates": PostService asks for posts close to the viewer's interests.</summary>
public class ForYouCandidatesRpcConsumer : BackgroundService
{
    public const string QueueName = "search.foryou.candidates";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ForYouCandidatesRpcConsumer> _logger;
    private IConnection? _connection;
    private IChannel? _channel;

    public ForYouCandidatesRpcConsumer(IServiceProvider serviceProvider, ILogger<ForYouCandidatesRpcConsumer> logger)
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
        await _channel.QueueDeclareAsync(QueueName, durable: false, exclusive: false, autoDelete: false,
            arguments: null, cancellationToken: stoppingToken);
        await _channel.BasicQosAsync(0, 4, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, ea) => HandleAsync(ea, stoppingToken);
        await _channel.BasicConsumeAsync(QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

        _logger.LogInformation("ForYouCandidatesRpcConsumer started on {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        var response = new ForYouCandidatesRpcResponse();
        try
        {
            var request = JsonSerializer.Deserialize<ForYouCandidatesRpcRequest>(Encoding.UTF8.GetString(ea.Body.ToArray()));
            if (request is not null)
            {
                using var scope = _serviceProvider.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IForYouCandidateService>();
                response.Candidates = await service.GetCandidatesAsync(request, ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing RPC on {Queue}", QueueName);
        }

        var replyTo = ea.BasicProperties?.ReplyTo;
        if (!string.IsNullOrEmpty(replyTo) && _channel != null)
        {
            var props = new BasicProperties { CorrelationId = ea.BasicProperties?.CorrelationId };
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response));
            await _channel.BasicPublishAsync(string.Empty, replyTo, false, props, body, ct);
        }

        if (_channel != null) await _channel.BasicAckAsync(ea.DeliveryTag, false, ct);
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
            _logger.LogWarning(ex, "Error while cleaning up ForYouCandidatesRpcConsumer connection");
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

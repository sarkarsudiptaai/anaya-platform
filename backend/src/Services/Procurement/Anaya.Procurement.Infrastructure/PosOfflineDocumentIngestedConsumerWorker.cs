using System.Text;
using System.Text.Json;
using Anaya.Procurement.Application.Consumers;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Anaya.Procurement.Infrastructure;

/// <summary>
/// Consumer of PosOfflineDocumentIngested on the "anaya.events" exchange
/// (Slice 7 handheld downstream) through
/// <see cref="PosOfflineDocumentIngestedHandler"/> (inbox-idempotent).
/// Handler saves its own transaction; worker acks only on success,
/// business failure nacks with requeue — never silently lost.
/// </summary>
public sealed class PosOfflineDocumentIngestedConsumerWorker : BackgroundService
{
    private const string Exchange = "anaya.events";
    private const string Queue = "procurement.pos-offline-document";
    private const string RoutingKey = "PosOfflineDocumentIngested";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger<PosOfflineDocumentIngestedConsumerWorker> _logger;
    private IConnection? _connection;
    private IModel? _channel;

    public PosOfflineDocumentIngestedConsumerWorker(IServiceProvider services, IConfiguration config,
        ILogger<PosOfflineDocumentIngestedConsumerWorker> logger)
    {
        _services = services;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                EnsureChannel();
                // Block until stopped or the channel closes; then reconnect.
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "PosOfflineDocumentIngested consumer failed; reconnecting in {Delay}s.", ReconnectDelay.TotalSeconds);
                CloseChannel();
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

    private void EnsureChannel()
    {
        if (_channel is { IsOpen: true })
        {
            return;
        }

        CloseChannel();
        var factory = new ConnectionFactory
        {
            HostName = _config["RabbitMQ:Host"] ?? "localhost",
            UserName = _config["RabbitMQ:Username"] ?? "guest",
            Password = _config["RabbitMQ:Password"] ?? "guest",
            AutomaticRecoveryEnabled = true,
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        _channel.ExchangeDeclare(Exchange, ExchangeType.Topic, durable: true);
        ConsumerDeadLetter.DeclareConsumerQueue(_channel, Queue); // Slice 14 S-E12.1 DLQ+retry
        _channel.QueueBind(Queue, Exchange, RoutingKey);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += OnMessageAsync;
        _channel.BasicConsume(Queue, autoAck: false, consumer);
        _logger.LogInformation("Subscribed to {RoutingKey} on queue {Queue}.", RoutingKey, Queue);
    }

    private async Task OnMessageAsync(object sender, BasicDeliverEventArgs args)
    {
        var channel = ((AsyncEventingBasicConsumer)sender).Model;
        try
        {
            var evt = JsonSerializer.Deserialize<PosOfflineDocumentIngested>(
                Encoding.UTF8.GetString(args.Body.ToArray()), Json);
            if (evt is null)
            {
                channel.BasicAck(args.DeliveryTag, multiple: false);
                return;
            }

            using var scope = _services.CreateScope();
            // The worker scope has no HTTP request, so without this the tenant provider
            // would fall back to the default tenant and the outbox rows this handler
            // writes would carry the wrong tenant_id. Set it from the event first; the
            // override lives only in this scope and can never leak across messages.
            scope.ServiceProvider.GetRequiredService<IOverrideableTenantProvider>().OverrideTenantId = evt.TenantId;
            var handler = scope.ServiceProvider.GetRequiredService<PosOfflineDocumentIngestedHandler>();
            var result = await handler.HandleAsync(evt, CancellationToken.None);
            if (result.IsFailure)
            {
                // Business failure (e.g. a posting rule rejected the event):
                // requeue so the event is not silently lost. The handler
                // never saved, so a retry re-attempts cleanly; a redelivery
                // after a successful save is a no-op via inbox_events.
                _logger.LogWarning("PosOfflineDocumentIngested {IngestionId} failed: {Error}; requeueing.",
                    evt.IngestionId, result.Error!.Message);
                ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue); // Slice 14 S-E12.1
                return;
            }

            channel.BasicAck(args.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            // Postgres down (or a bad payload shape): requeue so the event is not lost.
            _logger.LogWarning(ex, "Failed to record PosOfflineDocumentIngested; requeueing.");
            ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue); // Slice 14 S-E12.1
        }
    }

    private void CloseChannel()
    {
        try
        {
            _channel?.Close();
            _channel?.Dispose();
            _connection?.Close();
            _connection?.Dispose();
        }
        catch
        {
            // Best effort on shutdown / reconnect.
        }

        _channel = null;
        _connection = null;
    }

    public override void Dispose()
    {
        CloseChannel();
        base.Dispose();
    }
}

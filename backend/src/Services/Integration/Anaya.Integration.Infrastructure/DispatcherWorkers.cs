using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anaya.Integration.Application.Services;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Anaya.Integration.Infrastructure;

/// <summary>
/// Slice 14 (S-E15.1): dispatcher worker — ticks every 30s and dispatches
/// due webhook deliveries (signed, retry/backoff, DLQ, receipts via
/// IntegrationOpsService). Transport is config-gated; disabled means
/// NOT_CONFIGURED receipts and nothing sent.
/// </summary>
public sealed class WebhookDispatcherWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<WebhookDispatcherWorker> _logger;

    public WebhookDispatcherWorker(IServiceProvider services,
        ILogger<WebhookDispatcherWorker> logger)
    {
        _services = services; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var ops = scope.ServiceProvider
                    .GetRequiredService<IntegrationOpsService>();
                var summary = await ops.DispatchDueAsync(ct: stoppingToken);
                if (summary.Attempted > 0)
                    _logger.LogInformation(
                        "Webhook dispatch tick: {Summary}", summary);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Webhook dispatcher tick failed; retrying.");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>
/// Slice 14 (S-E15.4): event→webhook subscription routing. Consumes
/// anaya.events (#) on its own queue, reads tenantId from the payload,
/// and fans out to matching ACTIVE subscriptions of that tenant only.
/// Integration's own outcome events are skipped (no self-loop). Failures
/// go through the S-E12.1 retry/DLQ path, never requeue-forever.
/// </summary>
public sealed class EventRouterConsumerWorker : BackgroundService
{
    private const string Exchange = "anaya.events";
    private const string Queue = "integration.event-router";
    private static readonly string[] SkipPrefixes =
    {
        "Webhook", "ImportJob", "ExportJob", "ExternalSystem",
        "ImportRowsCommitted", "ExportGenerated",
    };

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger<EventRouterConsumerWorker> _logger;
    private IConnection? _connection;
    private IModel? _channel;

    public EventRouterConsumerWorker(IServiceProvider services,
        IConfiguration config, ILogger<EventRouterConsumerWorker> logger)
    {
        _services = services; _config = config; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                EnsureChannel();
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Event router consumer failed; reconnecting.");
                CloseChannel();
                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private void EnsureChannel()
    {
        if (_channel is { IsOpen: true }) return;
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
        ConsumerDeadLetter.DeclareConsumerQueue(_channel, Queue);
        _channel.QueueBind(Queue, Exchange, "#");
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += OnMessageAsync;
        _channel.BasicConsume(Queue, autoAck: false, consumer);
        _logger.LogInformation("Event router subscribed on queue {Queue}.", Queue);
    }

    private async Task OnMessageAsync(object sender, BasicDeliverEventArgs args)
    {
        var channel = ((AsyncEventingBasicConsumer)sender).Model;
        try
        {
            var eventType = args.RoutingKey;
            if (SkipPrefixes.Any(p => eventType.StartsWith(p, StringComparison.Ordinal)))
            {
                channel.BasicAck(args.DeliveryTag, multiple: false);
                return;
            }
            var payload = Encoding.UTF8.GetString(args.Body.ToArray());
            var tenantId = TenantOf(payload);
            if (tenantId == Guid.Empty)
            {
                // No tenant on the payload: cannot route tenant-scoped —
                // ack (not poison; other consumers own this event).
                channel.BasicAck(args.DeliveryTag, multiple: false);
                return;
            }
            var sourceId = args.BasicProperties?.MessageId
                ?? Convert.ToHexString(SHA256.HashData(args.Body.ToArray()))
                    .ToLowerInvariant();
            using var scope = _services.CreateScope();
            scope.ServiceProvider.GetRequiredService<IOverrideableTenantProvider>()
                .OverrideTenantId = tenantId;
            var ops = scope.ServiceProvider.GetRequiredService<IntegrationOpsService>();
            await ops.RouteEventAsync(tenantId, eventType, sourceId, payload);
            channel.BasicAck(args.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Event routing failed; retry/DLQ path.");
            ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue);
        }
    }

    public static Guid TenantOf(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            foreach (var name in new[] { "tenantId", "TenantId" })
            {
                if (doc.RootElement.TryGetProperty(name, out var el)
                    && Guid.TryParse(el.GetString(), out var id))
                    return id;
            }
        }
        catch (JsonException) { /* not JSON: unroutable */ }
        return Guid.Empty;
    }

    private void CloseChannel()
    {
        try
        {
            _channel?.Close(); _channel?.Dispose();
            _connection?.Close(); _connection?.Dispose();
        }
        catch { /* best effort */ }
        _channel = null; _connection = null;
    }

    public override void Dispose()
    {
        CloseChannel();
        base.Dispose();
    }
}

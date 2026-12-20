using System.Text;
using System.Text.Json;
using Anaya.Pos.Application.Consumers;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Anaya.Pos.Infrastructure;

/// <summary>
/// Master propagation consumer (S-E3.5): one queue bound to every Catalog /
/// Pricing master routing key, dispatching to
/// <see cref="MasterPropagationHandler"/> which upserts the POS pack +
/// change feed. Same ack/nack discipline as ReturnReceived: ack on success
/// (redelivery is an inbox no-op), nack/requeue on failure so a master
/// change is never silently lost (DLQ is S-E12.1).
/// </summary>
public sealed class MasterPropagationConsumerWorker : BackgroundService
{
    private const string Exchange = "anaya.events";
    private const string Queue = "pos.master-propagation";
    private static readonly string[] RoutingKeys =
    {
        nameof(CatalogSkuCreated), nameof(CatalogSkuUpdated),
        nameof(CatalogCategoryCreated), nameof(CatalogCategoryUpdated),
        nameof(CatalogUomCreated), nameof(CatalogUomUpdated),
        nameof(CatalogTaxSlabCreated), nameof(CatalogHsnMasterCreated),
        nameof(PricingPriceChanged), nameof(PricingPromotionCreated),
        // Slice 10 Part B customer pack producer.
        nameof(CustomerCreated), nameof(CustomerUpdated),
        nameof(CustomerTillSnapshotChanged), nameof(CustomerConsentChanged),
        nameof(CustomerMerged), nameof(CustomerErased),
        nameof(LoyaltyPointsEarned), nameof(LoyaltyPointsRedeemed),
        nameof(LoyaltyPointsAdjusted), nameof(LoyaltyPointsClawedBack),
        nameof(LoyaltyPointsExpired), nameof(LoyaltyTierChanged),
        nameof(CustomerCreditLimitChanged), nameof(CustomerCreditDebited),
        nameof(CustomerCreditRepaid),
    };
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger<MasterPropagationConsumerWorker> _logger;
    private IConnection? _connection;
    private IModel? _channel;

    public MasterPropagationConsumerWorker(IServiceProvider services, IConfiguration config,
        ILogger<MasterPropagationConsumerWorker> logger)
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
                _logger.LogWarning(ex,
                    "Master propagation consumer failed; reconnecting in {Delay}s.",
                    ReconnectDelay.TotalSeconds);
                CloseChannel();
                try { await Task.Delay(ReconnectDelay, stoppingToken); }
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
        ConsumerDeadLetter.DeclareConsumerQueue(_channel, Queue); // Slice 14 S-E12.1 DLQ+retry
        foreach (var key in RoutingKeys) _channel.QueueBind(Queue, Exchange, key);
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += OnMessageAsync;
        _channel.BasicConsume(Queue, autoAck: false, consumer);
        _logger.LogInformation("Subscribed to master events on queue {Queue}.", Queue);
    }

    private async Task OnMessageAsync(object sender, BasicDeliverEventArgs args)
    {
        var channel = ((AsyncEventingBasicConsumer)sender).Model;
        try
        {
            var body = Encoding.UTF8.GetString(args.Body.ToArray());
            using var scope = _services.CreateScope();
            var handler = scope.ServiceProvider.GetRequiredService<MasterPropagationHandler>();
            var tenantOverride = scope.ServiceProvider
                .GetRequiredService<IOverrideableTenantProvider>();
            Result? result = args.RoutingKey switch
            {
                nameof(CatalogSkuCreated) => await DispatchAsync<CatalogSkuCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogSkuUpdated) => await DispatchAsync<CatalogSkuUpdated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogCategoryCreated) => await DispatchAsync<CatalogCategoryCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogCategoryUpdated) => await DispatchAsync<CatalogCategoryUpdated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogUomCreated) => await DispatchAsync<CatalogUomCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogUomUpdated) => await DispatchAsync<CatalogUomUpdated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogTaxSlabCreated) => await DispatchAsync<CatalogTaxSlabCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CatalogHsnMasterCreated) => await DispatchAsync<CatalogHsnMasterCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(PricingPriceChanged) => await DispatchAsync<PricingPriceChanged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(PricingPromotionCreated) => await DispatchAsync<PricingPromotionCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerCreated) => await DispatchAsync<CustomerCreated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerUpdated) => await DispatchAsync<CustomerUpdated>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerTillSnapshotChanged) => await DispatchAsync<CustomerTillSnapshotChanged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerConsentChanged) => await DispatchAsync<CustomerConsentChanged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerMerged) => await DispatchAsync<CustomerMerged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerErased) => await DispatchAsync<CustomerErased>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyPointsEarned) => await DispatchAsync<LoyaltyPointsEarned>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyPointsRedeemed) => await DispatchAsync<LoyaltyPointsRedeemed>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyPointsAdjusted) => await DispatchAsync<LoyaltyPointsAdjusted>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyPointsClawedBack) => await DispatchAsync<LoyaltyPointsClawedBack>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyPointsExpired) => await DispatchAsync<LoyaltyPointsExpired>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(LoyaltyTierChanged) => await DispatchAsync<LoyaltyTierChanged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerCreditLimitChanged) => await DispatchAsync<CustomerCreditLimitChanged>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerCreditDebited) => await DispatchAsync<CustomerCreditDebited>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                nameof(CustomerCreditRepaid) => await DispatchAsync<CustomerCreditRepaid>(
                    body, e => e.TenantId, tenantOverride,
                    e => handler.HandleAsync(e, CancellationToken.None)),
                _ => null,
            };
            if (result is null || result.IsSuccess)
            {
                channel.BasicAck(args.DeliveryTag, multiple: false);
            }
            else
            {
                _logger.LogWarning("Master event {RoutingKey} failed: {Error}; requeueing.",
                    args.RoutingKey, result.Error!.Message);
                ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue); // Slice 14 S-E12.1
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record master event; requeueing.");
            ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue); // Slice 14 S-E12.1
        }
    }

    private static async Task<Result?> DispatchAsync<TEvent>(string body,
        Func<TEvent, Guid> tenantOf, IOverrideableTenantProvider tenantOverride,
        Func<TEvent, Task<Result>> handle) where TEvent : class
    {
        var evt = JsonSerializer.Deserialize<TEvent>(body, Json);
        if (evt is null) return null;
        tenantOverride.OverrideTenantId = tenantOf(evt);
        return await handle(evt);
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

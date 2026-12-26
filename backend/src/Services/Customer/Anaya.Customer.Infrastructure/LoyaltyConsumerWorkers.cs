using System.Text;
using System.Text.Json;
using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Consumers;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Anaya.Customer.Infrastructure;

// Slice 10 Part A consumer workers, following the Inventory pattern
// (PosSaleCompletedConsumerWorker): durable queue per event on the
// "anaya.events" exchange, tenant override from the event, ack on success,
// nack+requeue on failure so nothing is silently lost, reconnect loop that
// never crashes the API. Handlers are inbox-idempotent.

public abstract class LoyaltyConsumerWorker<TEvent> : BackgroundService
{
    private const string Exchange = "anaya.events";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger _logger;
    private IConnection? _connection;
    private IModel? _channel;

    protected LoyaltyConsumerWorker(IServiceProvider services, IConfiguration config,
        ILogger logger)
    {
        _services = services;
        _config = config;
        _logger = logger;
    }

    protected abstract string Queue { get; }
    protected abstract string RoutingKey { get; }
    protected abstract Guid TenantOf(TEvent evt);
    protected abstract Task<Result> DispatchAsync(IServiceProvider scope, TEvent evt,
        CancellationToken ct);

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
                    "{RoutingKey} consumer failed; reconnecting in {Delay}s.",
                    RoutingKey, ReconnectDelay.TotalSeconds);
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
        _logger.LogInformation("Subscribed to {RoutingKey} on queue {Queue}.",
            RoutingKey, Queue);
    }

    private async Task OnMessageAsync(object sender, BasicDeliverEventArgs args)
    {
        var channel = ((AsyncEventingBasicConsumer)sender).Model;
        try
        {
            var evt = JsonSerializer.Deserialize<TEvent>(
                Encoding.UTF8.GetString(args.Body.ToArray()), Json);
            if (evt is null)
            {
                channel.BasicAck(args.DeliveryTag, multiple: false);
                return;
            }

            using var scope = _services.CreateScope();
            scope.ServiceProvider.GetRequiredService<IOverrideableTenantProvider>()
                .OverrideTenantId = TenantOf(evt);
            var result = await DispatchAsync(scope.ServiceProvider, evt,
                CancellationToken.None);
            if (result.IsFailure)
            {
                _logger.LogWarning("{RoutingKey} failed: {Error}; requeueing.",
                    RoutingKey, result.Error!.Message);
                ConsumerDeadLetter.NackOrDeadLetter(channel, args, Queue); // Slice 14 S-E12.1
                return;
            }

            channel.BasicAck(args.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record {RoutingKey}; requeueing.", RoutingKey);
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

public sealed class PosSaleCompletedConsumerWorker
    : LoyaltyConsumerWorker<PosSaleCompleted>
{
    public PosSaleCompletedConsumerWorker(IServiceProvider services,
        IConfiguration config, ILogger<PosSaleCompletedConsumerWorker> logger)
        : base(services, config, logger)
    {
    }

    protected override string Queue => "customer.pos-sale-completed";
    protected override string RoutingKey => "PosSaleCompleted";
    protected override Guid TenantOf(PosSaleCompleted evt) => evt.TenantId;

    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosSaleCompleted evt, CancellationToken ct)
        => scope.GetRequiredService<PosSaleCompletedHandler>().HandleAsync(evt, ct);
}

/// <summary>Slice 10 Part B: attach-after retroactive earn.</summary>
public sealed class PosSaleCustomerAttachedConsumerWorker
    : LoyaltyConsumerWorker<PosSaleCustomerAttached>
{
    public PosSaleCustomerAttachedConsumerWorker(IServiceProvider services,
        IConfiguration config,
        ILogger<PosSaleCustomerAttachedConsumerWorker> logger)
        : base(services, config, logger)
    {
    }

    protected override string Queue => "customer.pos-sale-customer-attached";
    protected override string RoutingKey => "PosSaleCustomerAttached";
    protected override Guid TenantOf(PosSaleCustomerAttached evt) => evt.TenantId;

    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosSaleCustomerAttached evt, CancellationToken ct)
        => scope.GetRequiredService<PosSaleCompletedHandler>().HandleAsync(evt, ct);
}

public sealed class PosSaleVoidedConsumerWorker : LoyaltyConsumerWorker<PosSaleVoided>
{
    public PosSaleVoidedConsumerWorker(IServiceProvider services,
        IConfiguration config, ILogger<PosSaleVoidedConsumerWorker> logger)
        : base(services, config, logger)
    {
    }

    protected override string Queue => "customer.pos-sale-voided";
    protected override string RoutingKey => "PosSaleVoided";
    protected override Guid TenantOf(PosSaleVoided evt) => evt.TenantId;

    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosSaleVoided evt, CancellationToken ct)
        => scope.GetRequiredService<PosSaleVoidedHandler>().HandleAsync(evt, ct);
}

public sealed class ReturnRefundedConsumerWorker : LoyaltyConsumerWorker<ReturnRefunded>
{
    public ReturnRefundedConsumerWorker(IServiceProvider services,
        IConfiguration config, ILogger<ReturnRefundedConsumerWorker> logger)
        : base(services, config, logger)
    {
    }

    protected override string Queue => "customer.return-refunded";
    protected override string RoutingKey => "ReturnRefunded";
    protected override Guid TenantOf(ReturnRefunded evt) => evt.TenantId;

    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        ReturnRefunded evt, CancellationToken ct)
        => scope.GetRequiredService<ReturnRefundedHandler>().HandleAsync(evt, ct);
}

public sealed class OrderCancelledLoyaltyConsumerWorker
    : LoyaltyConsumerWorker<OrderCancelled>
{
    public OrderCancelledLoyaltyConsumerWorker(IServiceProvider services,
        IConfiguration config, ILogger<OrderCancelledLoyaltyConsumerWorker> logger)
        : base(services, config, logger)
    {
    }

    protected override string Queue => "customer.order-cancelled-loyalty";
    protected override string RoutingKey => "OrderCancelled";
    protected override Guid TenantOf(OrderCancelled evt) => evt.TenantId;

    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        OrderCancelled evt, CancellationToken ct)
        => scope.GetRequiredService<OrderCancelledLoyaltyHandler>()
            .HandleAsync(evt, ct);
}

/// <summary>
/// Scheduled points-expiry sweep (S-E13.2): every
/// Loyalty:ExpirySweepIntervalHours (default 24), for each tenant with
/// loyalty accounts, expire due lots and emit the liability feed. Tenant
/// discovery bypasses the query filter; each tenant then runs in its own
/// scope with the tenant override set, exactly like a consumer.
/// </summary>
public sealed class PointsExpiryWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly LoyaltyOptions _options;
    private readonly ILogger<PointsExpiryWorker> _logger;

    public PointsExpiryWorker(IServiceProvider services, LoyaltyOptions options,
        ILogger<PointsExpiryWorker> logger)
    {
        _services = services;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the API finish starting (and migrations/DDL be applied) first.
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Points expiry sweep failed; will retry.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromHours(Math.Max(_options.ExpirySweepIntervalHours, 1)),
                    stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        List<Guid> tenantIds;
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerDbContext>();
            tenantIds = await db.LoyaltyAccounts.IgnoreQueryFilters()
                .Select(a => a.TenantId).Distinct().ToListAsync(ct);
        }

        foreach (var tenantId in tenantIds)
        {
            using var scope = _services.CreateScope();
            scope.ServiceProvider.GetRequiredService<IOverrideableTenantProvider>()
                .OverrideTenantId = tenantId;
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var result = await sender.Send(new ExpireDuePointsCommand(), ct);
            if (result.IsSuccess)
            {
                _logger.LogInformation(
                    "Points expiry tenant {TenantId}: {Points} points expired " +
                    "across {Accounts} accounts; liability {Liability}.",
                    tenantId, result.Value!.PointsExpired,
                    result.Value.AccountsTouched, result.Value.Liability.LiabilityRupees);
            }
        }
    }
}

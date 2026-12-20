using System.Text;
using System.Text.Json;
using Anaya.Finance.Application.Consumers;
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

namespace Anaya.Finance.Infrastructure;

// Slice 12 consumer workers, following the Inventory/Customer pattern
// (PosSaleCompletedConsumerWorker): durable queue per event on the
// "anaya.events" exchange, tenant override from the event, ack on success,
// nack+requeue on failure so nothing is silently lost, reconnect loop that
// never crashes the API. Handlers are inbox-idempotent.

public abstract class FinanceConsumerWorker<TEvent> : BackgroundService
{
    private const string Exchange = "anaya.events";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger _logger;
    private IConnection? _connection;
    private IModel? _channel;

    protected FinanceConsumerWorker(IServiceProvider services, IConfiguration config,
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


public sealed class FinancePosSaleCompletedWorker : FinanceConsumerWorker<PosSaleCompleted>
{
    public FinancePosSaleCompletedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinancePosSaleCompletedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.pos-sale-completed";
    protected override string RoutingKey => "PosSaleCompleted";
    protected override Guid TenantOf(PosSaleCompleted evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosSaleCompleted evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinancePosSaleVoidedWorker : FinanceConsumerWorker<PosSaleVoided>
{
    public FinancePosSaleVoidedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinancePosSaleVoidedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.pos-sale-voided";
    protected override string RoutingKey => "PosSaleVoided";
    protected override Guid TenantOf(PosSaleVoided evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosSaleVoided evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceOrderInvoiceIssuedWorker : FinanceConsumerWorker<OrderInvoiceIssued>
{
    public FinanceOrderInvoiceIssuedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceOrderInvoiceIssuedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.order-invoice-issued";
    protected override string RoutingKey => "OrderInvoiceIssued";
    protected override Guid TenantOf(OrderInvoiceIssued evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        OrderInvoiceIssued evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceProcurementGoodsReceivedWorker : FinanceConsumerWorker<ProcurementGoodsReceived>
{
    public FinanceProcurementGoodsReceivedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceProcurementGoodsReceivedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.goods-received";
    protected override string RoutingKey => "ProcurementGoodsReceived";
    protected override Guid TenantOf(ProcurementGoodsReceived evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        ProcurementGoodsReceived evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceProcurementInvoiceApprovedWorker : FinanceConsumerWorker<ProcurementInvoiceApproved>
{
    public FinanceProcurementInvoiceApprovedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceProcurementInvoiceApprovedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.supplier-invoice-approved";
    protected override string RoutingKey => "ProcurementInvoiceApproved";
    protected override Guid TenantOf(ProcurementInvoiceApproved evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        ProcurementInvoiceApproved evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceReturnRefundedWorker : FinanceConsumerWorker<ReturnRefunded>
{
    public FinanceReturnRefundedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceReturnRefundedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.return-refunded";
    protected override string RoutingKey => "ReturnRefunded";
    protected override Guid TenantOf(ReturnRefunded evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        ReturnRefunded evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinancePosDaySessionClosedWorker : FinanceConsumerWorker<PosDaySessionClosed>
{
    public FinancePosDaySessionClosedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinancePosDaySessionClosedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.pos-day-closed";
    protected override string RoutingKey => "PosDaySessionClosed";
    protected override Guid TenantOf(PosDaySessionClosed evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        PosDaySessionClosed evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceOrderCodCollectedWorker : FinanceConsumerWorker<OrderCodCollected>
{
    public FinanceOrderCodCollectedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceOrderCodCollectedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.cod-collected";
    protected override string RoutingKey => "OrderCodCollected";
    protected override Guid TenantOf(OrderCodCollected evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        OrderCodCollected evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceCourierSettlementApprovedWorker : FinanceConsumerWorker<CourierSettlementApproved>
{
    public FinanceCourierSettlementApprovedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceCourierSettlementApprovedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.courier-settlement";
    protected override string RoutingKey => "CourierSettlementApproved";
    protected override Guid TenantOf(CourierSettlementApproved evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        CourierSettlementApproved evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceCustomerCreditDebitedWorker : FinanceConsumerWorker<CustomerCreditDebited>
{
    public FinanceCustomerCreditDebitedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceCustomerCreditDebitedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.udhaar-debited";
    protected override string RoutingKey => "CustomerCreditDebited";
    protected override Guid TenantOf(CustomerCreditDebited evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        CustomerCreditDebited evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceCustomerCreditRepaidWorker : FinanceConsumerWorker<CustomerCreditRepaid>
{
    public FinanceCustomerCreditRepaidWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceCustomerCreditRepaidWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.udhaar-repaid";
    protected override string RoutingKey => "CustomerCreditRepaid";
    protected override Guid TenantOf(CustomerCreditRepaid evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        CustomerCreditRepaid evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceLoyaltyLiabilityReportedWorker : FinanceConsumerWorker<LoyaltyLiabilityReported>
{
    public FinanceLoyaltyLiabilityReportedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceLoyaltyLiabilityReportedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.loyalty-liability";
    protected override string RoutingKey => "LoyaltyLiabilityReported";
    protected override Guid TenantOf(LoyaltyLiabilityReported evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        LoyaltyLiabilityReported evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

public sealed class FinanceInventoryCogsPostedWorker : FinanceConsumerWorker<InventoryCogsPosted>
{
    public FinanceInventoryCogsPostedWorker(IServiceProvider services, IConfiguration config,
        ILogger<FinanceInventoryCogsPostedWorker> logger) : base(services, config, logger) { }
    protected override string Queue => "finance.cogs-posted";
    protected override string RoutingKey => "InventoryCogsPosted";
    protected override Guid TenantOf(InventoryCogsPosted evt) => evt.TenantId;
    protected override Task<Result> DispatchAsync(IServiceProvider scope,
        InventoryCogsPosted evt, CancellationToken ct)
        => scope.GetRequiredService<FinanceConsumers>().HandleAsync(evt, ct);
}

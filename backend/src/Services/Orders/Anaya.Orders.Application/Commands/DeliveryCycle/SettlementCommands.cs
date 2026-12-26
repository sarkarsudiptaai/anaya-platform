using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.DeliveryCycle;

// Slice 9 COD + courier settlement (S-E7.12), returns pickup (S-E7.8),
// partial allocation / substitution / cancel-after-pick (S-E7.9),
// channel ingestion (S-E7.13). Maker-checker actor from JWT claims.

public sealed record RecordCodCollectionCommand(Guid DeliveryId, RecordCodCollectionRequest Request)
    : ICommand<CodCollectionResponse>;
public sealed class RecordCodCollectionCommandValidator : AbstractValidator<RecordCodCollectionCommand>
{
    public RecordCodCollectionCommandValidator()
    {
        RuleFor(x => x.DeliveryId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Method).NotEmpty();
    }
}
public sealed class RecordCodCollectionCommandHandler
    : IRequestHandler<RecordCodCollectionCommand, Result<CodCollectionResponse>>
{
    private readonly ICodCollectionRepository _collections;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IActorProvider? _actor;
    public RecordCodCollectionCommandHandler(ICodCollectionRepository collections,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        IActorProvider? actor = null)
    { _collections = collections; _uow = uow; _outbox = outbox; _tenant = tenant; _actor = actor; }

    public async Task<Result<CodCollectionResponse>> Handle(RecordCodCollectionCommand cmd, CancellationToken ct)
    {
        var found = await _collections.ListAsync(c => c.DeliveryId == cmd.DeliveryId,
            new PaginationParams(1, 1), ct);
        if (found.Items.Count == 0)
            return Result<CodCollectionResponse>.Failure(Errors.NotFound("CodCollection"));
        var collection = found.Items[0];
        var recorded = collection.RecordCollection(cmd.Request.Amount, cmd.Request.Method,
            cmd.Request.Reference, _actor?.ActorId);
        if (recorded.IsFailure) return Result<CodCollectionResponse>.Failure(recorded.Error!);
        await _outbox.AddAsync("CodCollection", collection.Id, nameof(OrderCodCollected),
            new OrderCodCollected(_tenant.TenantId, collection.Id, collection.DeliveryId,
                collection.OrderId, collection.AmountDue, collection.AmountCollected,
                collection.Status, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CodCollectionResponse>.Success(CodCollectionResponse.From(collection));
    }
}

/// <summary>
/// Courier remittance matching: expected derives from the COD collections
/// named (never typed), remitted is the courier statement amount, shortage
/// is cased as SHORTAGE status, courier charge payable recorded.
/// </summary>
public sealed record CreateCourierSettlementCommand(CreateCourierSettlementRequest Request)
    : ICommand<CourierSettlementResponse>;
public sealed class CreateCourierSettlementCommandValidator
    : AbstractValidator<CreateCourierSettlementCommand>
{
    public CreateCourierSettlementCommandValidator()
    {
        RuleFor(x => x.Request.Courier).NotEmpty();
        RuleFor(x => x.Request.RemittanceReference).NotEmpty();
        RuleFor(x => x.Request.RemittedAmount).GreaterThanOrEqualTo(0);
    }
}
public sealed class CreateCourierSettlementCommandHandler
    : IRequestHandler<CreateCourierSettlementCommand, Result<CourierSettlementResponse>>
{
    private readonly ICodCollectionRepository _collections;
    private readonly ICourierSettlementRepository _settlements;
    private readonly ICourierSettlementLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IActorProvider? _actor;
    public CreateCourierSettlementCommandHandler(ICodCollectionRepository collections,
        ICourierSettlementRepository settlements, ICourierSettlementLineRepository lines,
        IUnitOfWork uow, IActorProvider? actor = null)
    { _collections = collections; _settlements = settlements; _lines = lines; _uow = uow; _actor = actor; }

    public async Task<Result<CourierSettlementResponse>> Handle(
        CreateCourierSettlementCommand cmd, CancellationToken ct)
    {
        if (cmd.Request.CodCollectionIds.Count == 0)
            return Result<CourierSettlementResponse>.Failure(Errors.Validation(
                "A settlement must name at least one COD collection."));
        var collections = new List<Domain.CodCollection>();
        foreach (var id in cmd.Request.CodCollectionIds.Distinct())
        {
            var collection = await _collections.GetByIdAsync(id, ct);
            if (collection is null)
                return Result<CourierSettlementResponse>.Failure(Errors.NotFound("CodCollection"));
            if (collection.Status is not (Domain.CodCollection.Collected or Domain.CodCollection.Short))
                return Result<CourierSettlementResponse>.Failure(Errors.Validation(
                    $"COD collection {id} is {collection.Status}; only collected COD can settle."));
            collections.Add(collection);
        }
        var expected = collections.Sum(c => c.AmountCollected);
        var created = Domain.CourierSettlement.Create(cmd.Request.Courier,
            cmd.Request.RemittanceReference, expected, cmd.Request.RemittedAmount,
            cmd.Request.CourierChargePayable, _actor?.ActorId);
        if (created.IsFailure) return Result<CourierSettlementResponse>.Failure(created.Error!);
        var settlement = created.Value!;
        _settlements.Add(settlement);
        foreach (var collection in collections)
        {
            _lines.Add(Domain.CourierSettlementLine.Create(settlement.Id, collection.Id,
                collection.AmountCollected));
            var settled = collection.MarkSettled();
            if (settled.IsFailure) return Result<CourierSettlementResponse>.Failure(settled.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        return Result<CourierSettlementResponse>.Success(CourierSettlementResponse.From(settlement));
    }
}

public sealed record ApproveCourierSettlementCommand(Guid SettlementId)
    : ICommand<CourierSettlementResponse>;
public sealed class ApproveCourierSettlementCommandValidator
    : AbstractValidator<ApproveCourierSettlementCommand>
{
    public ApproveCourierSettlementCommandValidator() => RuleFor(x => x.SettlementId).NotEmpty();
}
public sealed class ApproveCourierSettlementCommandHandler
    : IRequestHandler<ApproveCourierSettlementCommand, Result<CourierSettlementResponse>>
{
    private readonly ICourierSettlementRepository _settlements;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IActorProvider? _actor;
    public ApproveCourierSettlementCommandHandler(ICourierSettlementRepository settlements,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        IActorProvider? actor = null)
    { _settlements = settlements; _uow = uow; _outbox = outbox; _tenant = tenant; _actor = actor; }

    public async Task<Result<CourierSettlementResponse>> Handle(
        ApproveCourierSettlementCommand cmd, CancellationToken ct)
    {
        var settlement = await _settlements.GetByIdAsync(cmd.SettlementId, ct);
        if (settlement is null)
            return Result<CourierSettlementResponse>.Failure(Errors.NotFound("CourierSettlement"));
        if (_actor?.ActorId is null)
            return Result<CourierSettlementResponse>.Failure(Errors.Validation(
                "Settlement approval requires an authenticated approver (JWT)."));
        var approved = settlement.Approve(_actor.ActorId.Value);
        if (approved.IsFailure) return Result<CourierSettlementResponse>.Failure(approved.Error!);
        await _outbox.AddAsync("CourierSettlement", settlement.Id,
            nameof(CourierSettlementApproved),
            new CourierSettlementApproved(_tenant.TenantId, settlement.Id, settlement.Courier,
                settlement.ExpectedAmount, settlement.RemittedAmount,
                settlement.ShortageAmount, settlement.CourierChargePayable,
                DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CourierSettlementResponse>.Success(CourierSettlementResponse.From(settlement));
    }
}

public sealed record CreatePickupRequestCommand(CreatePickupRequestRequest Request)
    : ICommand<PickupRequestResponse>;
public sealed class CreatePickupRequestCommandValidator : AbstractValidator<CreatePickupRequestCommand>
{
    public CreatePickupRequestCommandValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.PickupType).NotEmpty();
    }
}
public sealed class CreatePickupRequestCommandHandler
    : IRequestHandler<CreatePickupRequestCommand, Result<PickupRequestResponse>>
{
    private readonly IPickupRequestRepository _pickups;
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;
    public CreatePickupRequestCommandHandler(IPickupRequestRepository pickups,
        IOrderRepository orders, IUnitOfWork uow)
    { _pickups = pickups; _orders = orders; _uow = uow; }

    public async Task<Result<PickupRequestResponse>> Handle(CreatePickupRequestCommand cmd, CancellationToken ct)
    {
        if (await _orders.GetByIdAsync(cmd.Request.OrderId, ct) is null)
            return Result<PickupRequestResponse>.Failure(Errors.NotFound("Order"));
        var r = cmd.Request;
        var created = Domain.PickupRequest.Create(r.OrderId, r.ReturnId, r.DeliveryId,
            r.PickupType, r.SlotId, r.Address, r.Phone, r.Courier);
        if (created.IsFailure) return Result<PickupRequestResponse>.Failure(created.Error!);
        _pickups.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<PickupRequestResponse>.Success(PickupRequestResponse.From(created.Value!));
    }
}

public sealed record MarkPickupPickedUpCommand(Guid PickupId) : ICommand<PickupRequestResponse>;
public sealed class MarkPickupPickedUpCommandValidator : AbstractValidator<MarkPickupPickedUpCommand>
{
    public MarkPickupPickedUpCommandValidator() => RuleFor(x => x.PickupId).NotEmpty();
}
public sealed class MarkPickupPickedUpCommandHandler
    : IRequestHandler<MarkPickupPickedUpCommand, Result<PickupRequestResponse>>
{
    private readonly IPickupRequestRepository _pickups;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    public MarkPickupPickedUpCommandHandler(IPickupRequestRepository pickups,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    { _pickups = pickups; _uow = uow; _outbox = outbox; _tenant = tenant; }

    public async Task<Result<PickupRequestResponse>> Handle(MarkPickupPickedUpCommand cmd, CancellationToken ct)
    {
        var pickup = await _pickups.GetByIdAsync(cmd.PickupId, ct);
        if (pickup is null) return Result<PickupRequestResponse>.Failure(Errors.NotFound("PickupRequest"));
        var moved = pickup.MarkPickedUp();
        if (moved.IsFailure) return Result<PickupRequestResponse>.Failure(moved.Error!);
        await _outbox.AddAsync("PickupRequest", pickup.Id, nameof(ReturnsPickupReceived),
            new ReturnsPickupReceived(_tenant.TenantId, pickup.Id, pickup.OrderId,
                pickup.ReturnId, pickup.PickupType, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<PickupRequestResponse>.Success(PickupRequestResponse.From(pickup));
    }
}

/// <summary>
/// Partial ATP allocation (S-E7.9): allocate what is available per line,
/// remainder is an explicit backorder with a promise date — the old
/// full-allocation assertion is no longer the only path.
/// </summary>
public sealed record AllocatePartialOrderCommand(Guid OrderId, AllocatePartialRequest Request)
    : ICommand<OrderResponse>;
public sealed class AllocatePartialOrderCommandValidator : AbstractValidator<AllocatePartialOrderCommand>
{
    public AllocatePartialOrderCommandValidator() => RuleFor(x => x.OrderId).NotEmpty();
}
public sealed class AllocatePartialOrderCommandHandler
    : IRequestHandler<AllocatePartialOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;
    public AllocatePartialOrderCommandHandler(IOrderRepository orders,
        IOrderLineRepository lines, IUnitOfWork uow)
    { _orders = orders; _lines = lines; _uow = uow; }

    public async Task<Result<OrderResponse>> Handle(AllocatePartialOrderCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null) return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        if (order.Status is not (Domain.Order.Confirmed or Domain.Order.PartiallyAllocated))
            return Result<OrderResponse>.Failure(Errors.Validation(
                $"Only a CONFIRMED or PARTIALLY_ALLOCATED order can allocate (current status: {order.Status})."));
        foreach (var alloc in cmd.Request.Lines)
        {
            var line = await _lines.GetByIdAsync(alloc.OrderLineId, ct);
            if (line is null || line.OrderId != cmd.OrderId)
                return Result<OrderResponse>.Failure(Errors.NotFound("OrderLine"));
            var allocated = line.Allocate(alloc.Qty);
            if (allocated.IsFailure) return Result<OrderResponse>.Failure(allocated.Error!);
        }
        var all = await Orders.OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        var fully = all.All(l => l.QtyAllocated >= l.QtyOrdered);
        var moved = fully ? order.Allocate() : order.MarkPartiallyAllocated();
        if (moved.IsFailure) return Result<OrderResponse>.Failure(moved.Error!);
        if (cmd.Request.PromiseDate.HasValue)
        {
            var promised = order.SetPromiseDate(cmd.Request.PromiseDate.Value);
            if (promised.IsFailure) return Result<OrderResponse>.Failure(promised.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}

public sealed record SubstituteOrderLineCommand(Guid OrderId, Guid OrderLineId,
    SubstituteLineRequest Request) : ICommand<OrderLineResponse>;
public sealed class SubstituteOrderLineCommandValidator : AbstractValidator<SubstituteOrderLineCommand>
{
    public SubstituteOrderLineCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.OrderLineId).NotEmpty();
        RuleFor(x => x.Request.SubstituteSkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}
public sealed class SubstituteOrderLineCommandHandler
    : IRequestHandler<SubstituteOrderLineCommand, Result<OrderLineResponse>>
{
    private readonly IOrderLineRepository _lines;
    private readonly IOrderLineSubstitutionRepository _substitutions;
    private readonly IUnitOfWork _uow;
    private readonly IActorProvider? _actor;
    public SubstituteOrderLineCommandHandler(IOrderLineRepository lines,
        IOrderLineSubstitutionRepository substitutions, IUnitOfWork uow,
        IActorProvider? actor = null)
    { _lines = lines; _substitutions = substitutions; _uow = uow; _actor = actor; }

    public async Task<Result<OrderLineResponse>> Handle(SubstituteOrderLineCommand cmd, CancellationToken ct)
    {
        var line = await _lines.GetByIdAsync(cmd.OrderLineId, ct);
        if (line is null || line.OrderId != cmd.OrderId)
            return Result<OrderLineResponse>.Failure(Errors.NotFound("OrderLine"));
        if (cmd.Request.Qty > line.QtyBackordered)
            return Result<OrderLineResponse>.Failure(Errors.Validation(
                $"Substitution qty exceeds the backordered qty {line.QtyBackordered}."));
        var created = Domain.OrderLineSubstitution.Create(line.Id,
            cmd.Request.SubstituteSkuId, cmd.Request.Qty, cmd.Request.Reason,
            _actor?.ActorId);
        if (created.IsFailure) return Result<OrderLineResponse>.Failure(created.Error!);
        _substitutions.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<OrderLineResponse>.Success(OrderLineResponse.From(line));
    }
}

/// <summary>
/// Cancel-after-pick (S-E7.9): supervised — approver from JWT must differ
/// from the order creator, reason required; reservation release rides
/// OrderCancelled (wasConfirmed) exactly like a normal cancel.
/// </summary>
public sealed record CancelOrderAfterPickCommand(Guid OrderId, CancelAfterPickRequest Request)
    : ICommand<OrderResponse>;
public sealed class CancelOrderAfterPickCommandValidator : AbstractValidator<CancelOrderAfterPickCommand>
{
    public CancelOrderAfterPickCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.Request.Reason).NotEmpty();
    }
}
public sealed class CancelOrderAfterPickCommandHandler
    : IRequestHandler<CancelOrderAfterPickCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IActorProvider? _actor;
    public CancelOrderAfterPickCommandHandler(IOrderRepository orders,
        IOrderLineRepository lines, IB2bCustomerRepository customers, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant, IActorProvider? actor = null)
    {
        _orders = orders; _lines = lines; _customers = customers; _uow = uow;
        _outbox = outbox; _tenant = tenant; _actor = actor;
    }

    public async Task<Result<OrderResponse>> Handle(CancelOrderAfterPickCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null) return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        if (_actor?.ActorId is null)
            return Result<OrderResponse>.Failure(Errors.Validation(
                "Cancel-after-pick requires an authenticated approver (JWT)."));
        if (order.CreatedBy.HasValue && order.CreatedBy.Value == _actor.ActorId.Value)
            return Result<OrderResponse>.Failure(Errors.Validation(
                "Maker-checker: the order creator cannot approve its cancel-after-pick."));
        if (order.B2bCustomerId.HasValue)
        {
            var customer = await _customers.GetByIdAsync(order.B2bCustomerId.Value, ct);
            if (customer is not null)
            {
                var released = customer.ReleaseCredit(order.TotalAmount);
                if (released.IsFailure) return Result<OrderResponse>.Failure(released.Error!);
            }
        }
        var cancelled = order.CancelAfterPick(cmd.Request.Reason);
        if (cancelled.IsFailure) return Result<OrderResponse>.Failure(cancelled.Error!);
        var lines = await Orders.OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        await _outbox.AddAsync("Order", order.Id, nameof(OrderCancelled),
            new OrderCancelled(_tenant.TenantId, order.Id, order.OrderNumber,
                order.B2bCustomerId, true,
                lines.Select(l => new OrderLineItem(l.SkuId, l.QtyOrdered)).ToList(),
                DateTimeOffset.UtcNow, order.CustomerId, order.LoyaltyPointsRedeemed), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}

/// <summary>
/// Channel/B2B ingestion (S-E7.13): external order lands in staging;
/// mapping-required rows wait in the mapping queue; clean rows import to
/// a DRAFT order idempotently (external id + idempotency key). No
/// marketplace vendor is invented — payload is opaque JSON.
/// </summary>
public sealed record ImportChannelOrderCommand(ChannelImportRequest Request)
    : ICommand<ChannelOrderImportResponse>;
public sealed class ImportChannelOrderCommandValidator : AbstractValidator<ImportChannelOrderCommand>
{
    public ImportChannelOrderCommandValidator()
    {
        RuleFor(x => x.Request.ChannelId).NotEmpty();
        RuleFor(x => x.Request.ExternalOrderId).NotEmpty();
        RuleFor(x => x.Request.OrderNumber).NotEmpty();
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty();
    }
}
public sealed class ImportChannelOrderCommandHandler
    : IRequestHandler<ImportChannelOrderCommand, Result<ChannelOrderImportResponse>>
{
    private readonly IChannelOrderImportRepository _imports;
    private readonly IChannelRepository _channels;
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IUnitOfWork _uow;
    public ImportChannelOrderCommandHandler(IChannelOrderImportRepository imports,
        IChannelRepository channels, IOrderRepository orders,
        IOrderLineRepository lines, IUnitOfWork uow)
    { _imports = imports; _channels = channels; _orders = orders; _lines = lines; _uow = uow; }

    public async Task<Result<ChannelOrderImportResponse>> Handle(
        ImportChannelOrderCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var existing = await _imports.ListAsync(
            i => i.ChannelId == r.ChannelId && i.ExternalOrderId == r.ExternalOrderId,
            new PaginationParams(1, 1), ct);
        if (existing.Items.Count > 0)
            return Result<ChannelOrderImportResponse>.SuccessReplay(
                ChannelOrderImportResponse.From(existing.Items[0]));
        if (await _channels.GetByIdAsync(r.ChannelId, ct) is null)
            return Result<ChannelOrderImportResponse>.Failure(Errors.NotFound("Channel"));

        var created = Domain.ChannelOrderImport.Create(r.ChannelId, r.ExternalOrderId,
            r.PayloadJson, r.MappingRequired || r.Lines is null || r.Lines.Count == 0);
        if (created.IsFailure) return Result<ChannelOrderImportResponse>.Failure(created.Error!);
        var import = created.Value!;
        _imports.Add(import);

        if (import.Status == Domain.ChannelOrderImport.Received)
        {
            var orderCreated = Domain.Order.Create(r.OrderNumber, r.ChannelId, null, null,
                r.StoreId, DateOnly.FromDateTime(DateTime.UtcNow), r.IdempotencyKey);
            if (orderCreated.IsFailure)
                return Result<ChannelOrderImportResponse>.Failure(orderCreated.Error!);
            var order = orderCreated.Value!;
            _orders.Add(order);
            var orderLines = new List<Domain.OrderLine>();
            foreach (var lineReq in r.Lines!)
            {
                var lineCreated = Domain.OrderLine.Create(order.Id, lineReq.SkuId,
                    lineReq.QtyOrdered, lineReq.UnitPrice, lineReq.TaxRatePercent,
                    lineReq.HsnCode);
                if (lineCreated.IsFailure)
                    return Result<ChannelOrderImportResponse>.Failure(lineCreated.Error!);
                _lines.Add(lineCreated.Value!);
                orderLines.Add(lineCreated.Value!);
            }
            var recalculated = order.Recalculate(orderLines);
            if (recalculated.IsFailure)
                return Result<ChannelOrderImportResponse>.Failure(recalculated.Error!);
            var marked = import.MarkImported(order.Id);
            if (marked.IsFailure) return Result<ChannelOrderImportResponse>.Failure(marked.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ChannelOrderImportResponse>.Success(ChannelOrderImportResponse.From(import));
    }
}

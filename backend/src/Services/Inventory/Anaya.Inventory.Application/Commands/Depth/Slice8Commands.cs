using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
namespace Anaya.Inventory.Application.Commands.Depth;

/// <summary>S-E8.1: confirm receipt of a dispatched allocation (partial ok).
/// In-transit converts to physical; short remainder stays in transit with
/// variance recorded — never sellable at destination before this.</summary>
public sealed record ConfirmAllocationReceiptCommand(Guid AllocationId, decimal QtyReceived)
    : ICommand<StockAllocationResponse>;
public sealed class ConfirmAllocationReceiptCommandValidator : AbstractValidator<ConfirmAllocationReceiptCommand>
{
    public ConfirmAllocationReceiptCommandValidator()
    { RuleFor(x => x.AllocationId).NotEmpty(); RuleFor(x => x.QtyReceived).GreaterThan(0); }
}
public sealed class ConfirmAllocationReceiptCommandHandler
    : IRequestHandler<ConfirmAllocationReceiptCommand, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    public ConfirmAllocationReceiptCommandHandler(IStockAllocationRepository allocations,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    { _allocations = allocations; _posting = posting; _uow = uow; _outbox = outbox; _tenant = tenant; }
    public async Task<Result<StockAllocationResponse>> Handle(ConfirmAllocationReceiptCommand cmd, CancellationToken ct)
    {
        var allocation = await _allocations.GetByIdAsync(cmd.AllocationId, ct);
        if (allocation is null) return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockAllocation"));
        var confirmed = allocation.ConfirmReceipt(cmd.QtyReceived, DateTimeOffset.UtcNow);
        if (confirmed.IsFailure) return Result<StockAllocationResponse>.Failure(confirmed.Error!);
        var dest = allocation.ToStoreId!.Value;
        var reduced = await _posting.ReduceInTransitAsync(allocation.SkuId, dest, cmd.QtyReceived, ct);
        if (reduced.IsFailure) return Result<StockAllocationResponse>.Failure(reduced.Error!);
        var inRow = await _posting.PostInAsync(allocation.SkuId, dest, "ALLOCATION",
            allocation.Id, null, cmd.QtyReceived, null, null, null, ct,
            movementType: Domain.InventoryLedger.TransferIn);
        if (inRow.IsFailure) return Result<StockAllocationResponse>.Failure(inRow.Error!);
        if (allocation.Status == Domain.StockAllocation.Received)
            await _outbox.AddAsync("StockAllocation", allocation.Id, nameof(InventoryTransferCompleted),
                new InventoryTransferCompleted(_tenant.TenantId, allocation.SkuId,
                    allocation.FromStoreId, dest, allocation.QtyReceived, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(allocation));
    }
}

/// <summary>S-E8.8: partial release of a reservation hold.</summary>
public sealed record PartialReleaseReservationCommand(Guid ReservationId, decimal Qty)
    : ICommand<StockReservationResponse>;
public sealed class PartialReleaseReservationCommandValidator : AbstractValidator<PartialReleaseReservationCommand>
{
    public PartialReleaseReservationCommandValidator()
    { RuleFor(x => x.ReservationId).NotEmpty(); RuleFor(x => x.Qty).GreaterThan(0); }
}
public sealed class PartialReleaseReservationCommandHandler
    : IRequestHandler<PartialReleaseReservationCommand, Result<StockReservationResponse>>
{
    private readonly IStockReservationRepository _reservations;
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    public PartialReleaseReservationCommandHandler(IStockReservationRepository reservations,
        IStockBalanceRepository balances, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    { _reservations = reservations; _balances = balances; _uow = uow; _outbox = outbox; _tenant = tenant; }
    public async Task<Result<StockReservationResponse>> Handle(PartialReleaseReservationCommand cmd, CancellationToken ct)
    {
        var reservation = await _reservations.GetByIdAsync(cmd.ReservationId, ct);
        if (reservation is null) return Result<StockReservationResponse>.Failure(Errors.NotFound("StockReservation"));
        var released = reservation.ReleasePartial(cmd.Qty);
        if (released.IsFailure) return Result<StockReservationResponse>.Failure(released.Error!);
        var balance = await _balances.GetBySkuStoreAsync(reservation.SkuId, reservation.StoreId, ct);
        if (balance is null) return Result<StockReservationResponse>.Failure(Errors.NotFound("StockBalance"));
        var lifted = balance.ReleaseReserved(cmd.Qty);
        if (lifted.IsFailure) return Result<StockReservationResponse>.Failure(lifted.Error!);
        await _outbox.AddAsync("StockReservation", reservation.Id, nameof(InventoryReservationReleased),
            new InventoryReservationReleased(_tenant.TenantId, reservation.Id, reservation.SkuId,
                reservation.StoreId, cmd.Qty, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<StockReservationResponse>.Success(StockReservationResponse.From(reservation));
    }
}

/// <summary>S-E8.6: recount one line while count is IN_PROGRESS/COMPLETED (not POSTED).</summary>
public sealed record RecountCycleCountLineCommand(Guid CycleCountId, Guid LineId, decimal CountedQty)
    : ICommand<CycleCountLineResponse>;
public sealed class RecountCycleCountLineCommandValidator : AbstractValidator<RecountCycleCountLineCommand>
{
    public RecountCycleCountLineCommandValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty(); RuleFor(x => x.LineId).NotEmpty();
        RuleFor(x => x.CountedQty).GreaterThanOrEqualTo(0);
    }
}
public sealed class RecountCycleCountLineCommandHandler
    : IRequestHandler<RecountCycleCountLineCommand, Result<CycleCountLineResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly ICycleCountLineRepository _lines;
    private readonly IUnitOfWork _uow;
    public RecountCycleCountLineCommandHandler(ICycleCountRepository counts,
        ICycleCountLineRepository lines, IUnitOfWork uow)
    { _counts = counts; _lines = lines; _uow = uow; }
    public async Task<Result<CycleCountLineResponse>> Handle(RecountCycleCountLineCommand cmd, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(cmd.CycleCountId, ct);
        if (count is null) return Result<CycleCountLineResponse>.Failure(Errors.NotFound("CycleCount"));
        if (count.Status is not (Domain.CycleCount.InProgress or Domain.CycleCount.Completed))
            return Result<CycleCountLineResponse>.Failure(Errors.Validation(
                $"Recount is only allowed while IN_PROGRESS or COMPLETED (current: {count.Status})."));
        var line = await _lines.GetByIdAsync(cmd.LineId, ct);
        if (line is null || line.CycleCountId != cmd.CycleCountId)
            return Result<CycleCountLineResponse>.Failure(Errors.NotFound("CycleCountLine"));
        var recounted = line.Recount(cmd.CountedQty);
        if (recounted.IsFailure) return Result<CycleCountLineResponse>.Failure(recounted.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountLineResponse>.Success(CycleCountLineResponse.From(line));
    }
}

/// <summary>S-E8.12: create allocation policy + evaluate scarce split.</summary>
public sealed record CreateAllocationPolicyCommand(CreateAllocationPolicyRequest Request)
    : ICommand<AllocationPolicyResponse>;
public sealed class CreateAllocationPolicyCommandValidator : AbstractValidator<CreateAllocationPolicyCommand>
{
    public CreateAllocationPolicyCommandValidator()
    {
        RuleFor(x => x.Request.Channel).NotEmpty();
        RuleFor(x => x.Request.ChannelPriority).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Request.SafetyStockQty).GreaterThanOrEqualTo(0);
    }
}
public sealed class CreateAllocationPolicyCommandHandler
    : IRequestHandler<CreateAllocationPolicyCommand, Result<AllocationPolicyResponse>>
{
    private readonly IAllocationPolicyRepository _policies;
    private readonly IUnitOfWork _uow;
    public CreateAllocationPolicyCommandHandler(IAllocationPolicyRepository policies, IUnitOfWork uow)
    { _policies = policies; _uow = uow; }
    public async Task<Result<AllocationPolicyResponse>> Handle(CreateAllocationPolicyCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var created = Domain.AllocationPolicy.Create(r.Channel, r.StoreId, r.ChannelPriority,
            r.SafetyStockQty, r.AllowOverAllocation);
        if (created.IsFailure) return Result<AllocationPolicyResponse>.Failure(created.Error!);
        _policies.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<AllocationPolicyResponse>.Success(AllocationPolicyResponse.From(created.Value!));
    }
}
public sealed record EvaluateAllocationCommand(EvaluateAllocationRequest Request)
    : ICommand<EvaluateAllocationResponse>;
public sealed class EvaluateAllocationCommandHandler
    : IRequestHandler<EvaluateAllocationCommand, Result<EvaluateAllocationResponse>>
{
    private readonly IAllocationPolicyRepository _policies;
    private readonly IStockBalanceRepository _balances;
    public EvaluateAllocationCommandHandler(IAllocationPolicyRepository policies, IStockBalanceRepository balances)
    { _policies = policies; _balances = balances; }
    public async Task<Result<EvaluateAllocationResponse>> Handle(EvaluateAllocationCommand cmd, CancellationToken ct)
    {
        var balance = await _balances.GetBySkuStoreAsync(cmd.Request.SkuId, cmd.Request.StoreId, ct);
        var atp = balance?.Available() ?? 0m;
        var all = new List<Domain.AllocationPolicy>();
        var page = 1;
        while (true)
        {
            var result = await _policies.ListAsync(
                p => p.StoreId == null || p.StoreId == cmd.Request.StoreId,
                new PaginationParams(page, 100), ct);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0) break;
            page++;
        }
        // Store-specific policy wins over tenant-wide for same channel.
        var effective = all.GroupBy(p => p.Channel)
            .Select(g => g.OrderByDescending(p => p.StoreId.HasValue).First()).ToList();
        var grants = Domain.AllocationPolicyEngine.Evaluate(atp, effective,
            cmd.Request.Demands.Select(d => new Domain.AllocationPolicyEngine.Demand(d.Channel, d.Qty)).ToList());
        return Result<EvaluateAllocationResponse>.Success(
            new EvaluateAllocationResponse(cmd.Request.SkuId, cmd.Request.StoreId, atp, grants));
    }
}

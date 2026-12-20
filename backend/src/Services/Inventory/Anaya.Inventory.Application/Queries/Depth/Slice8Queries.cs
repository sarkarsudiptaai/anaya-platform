using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using MediatR;
namespace Anaya.Inventory.Application.Queries.Depth;

internal static class Paging
{
    public static async Task<List<T>> All<T>(Func<int, Task<PagedResult<T>>> fetch)
    {
        var all = new List<T>(); var page = 1;
        while (true)
        {
            var r = await fetch(page);
            all.AddRange(r.Items);
            if (all.Count >= r.Total || r.Items.Count == 0) break;
            page++;
        }
        return all;
    }
}

/// <summary>S-E8.3: batch balances, optionally near-expiry only.</summary>
public sealed record ListBatchBalancesQuery(Guid? SkuId, Guid? StoreId, int? ExpiringWithinDays)
    : IQuery<IReadOnlyList<BatchBalanceResponse>>;
public sealed class ListBatchBalancesQueryHandler
    : IRequestHandler<ListBatchBalancesQuery, Result<IReadOnlyList<BatchBalanceResponse>>>
{
    private readonly IBatchBalanceRepository _balances;
    private readonly IBatchRepository _batches;
    public ListBatchBalancesQueryHandler(IBatchBalanceRepository balances, IBatchRepository batches)
    { _balances = balances; _batches = batches; }
    public async Task<Result<IReadOnlyList<BatchBalanceResponse>>> Handle(ListBatchBalancesQuery q, CancellationToken ct)
    {
        var rows = await Paging.All(p => _balances.ListAsync(
            b => (q.SkuId == null || b.SkuId == q.SkuId) && (q.StoreId == null || b.StoreId == q.StoreId),
            new PaginationParams(p, 100), ct));
        var result = new List<BatchBalanceResponse>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var row in rows)
        {
            var batch = await _batches.GetByIdAsync(row.BatchId, ct);
            if (q.ExpiringWithinDays.HasValue &&
                (batch?.ExpiryDate is null || batch.ExpiryDate.Value > today.AddDays(q.ExpiringWithinDays.Value)
                 || batch.ExpiryDate.Value < today)) continue;
            result.Add(BatchBalanceResponse.From(row, batch));
        }
        return Result<IReadOnlyList<BatchBalanceResponse>>.Success(
            result.OrderBy(r => r.ExpiryDate ?? DateOnly.MaxValue).ToList());
    }
}

/// <summary>S-E8.3 FEFO: earliest-expiry active batch first; expired/recalled excluded.</summary>
public sealed record GetFefoPickQuery(Guid SkuId, Guid StoreId, decimal Qty) : IQuery<FefoPickResponse>;
public sealed class GetFefoPickQueryHandler : IRequestHandler<GetFefoPickQuery, Result<FefoPickResponse>>
{
    private readonly IBatchBalanceRepository _balances;
    private readonly IBatchRepository _batches;
    public GetFefoPickQueryHandler(IBatchBalanceRepository balances, IBatchRepository batches)
    { _balances = balances; _batches = batches; }
    public async Task<Result<FefoPickResponse>> Handle(GetFefoPickQuery q, CancellationToken ct)
    {
        if (q.Qty <= 0) return Result<FefoPickResponse>.Failure(Errors.Validation("Qty must be greater than zero."));
        var rows = await Paging.All(p => _balances.ListAsync(
            b => b.SkuId == q.SkuId && b.StoreId == q.StoreId, new PaginationParams(p, 100), ct));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var candidates = new List<(Domain.BatchBalance Row, Domain.Batch Batch)>();
        foreach (var row in rows.Where(r => r.AvailableQty > 0))
        {
            var batch = await _batches.GetByIdAsync(row.BatchId, ct);
            if (batch is null || batch.Status != Domain.Batch.Active) continue;
            if (batch.ExpiryDate.HasValue && batch.ExpiryDate.Value < today) continue;
            candidates.Add((row, batch));
        }
        var lines = new List<FefoPickLine>(); var remaining = q.Qty;
        foreach (var (row, batch) in candidates
            .OrderBy(c => c.Batch.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(c => c.Batch.CreatedAt))
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, row.AvailableQty);
            lines.Add(new FefoPickLine(batch.Id, batch.BatchCode, batch.ExpiryDate, take));
            remaining -= take;
        }
        return Result<FefoPickResponse>.Success(new FefoPickResponse(q.SkuId, q.StoreId,
            q.Qty, q.Qty - remaining, remaining, lines));
    }
}

/// <summary>S-E8.3 recall trace: every ledger movement of the batch + current balances.</summary>
public sealed record GetRecallTraceQuery(Guid BatchId) : IQuery<RecallTraceResponse>;
public sealed class GetRecallTraceQueryHandler : IRequestHandler<GetRecallTraceQuery, Result<RecallTraceResponse>>
{
    private readonly IBatchRepository _batches;
    private readonly IInventoryLedgerRepository _ledger;
    private readonly IBatchBalanceRepository _balances;
    public GetRecallTraceQueryHandler(IBatchRepository batches, IInventoryLedgerRepository ledger,
        IBatchBalanceRepository balances)
    { _batches = batches; _ledger = ledger; _balances = balances; }
    public async Task<Result<RecallTraceResponse>> Handle(GetRecallTraceQuery q, CancellationToken ct)
    {
        var batch = await _batches.GetByIdAsync(q.BatchId, ct);
        if (batch is null) return Result<RecallTraceResponse>.Failure(Errors.NotFound("Batch"));
        var movements = await Paging.All(p => _ledger.ListAsync(
            l => l.BatchId == q.BatchId, new PaginationParams(p, 100), ct));
        var balances = await Paging.All(p => _balances.ListAsync(
            b => b.BatchId == q.BatchId, new PaginationParams(p, 100), ct));
        return Result<RecallTraceResponse>.Success(new RecallTraceResponse(batch.Id,
            batch.BatchCode, batch.Status,
            movements.OrderBy(m => m.CreatedAt).Select(m => new RecallTraceLine(m.Id, m.StoreId,
                m.DocumentType, m.DocumentId, m.DocumentNumber, m.MovementType, m.Qty, m.CreatedAt)).ToList(),
            balances.Select(b => BatchBalanceResponse.From(b, batch)).ToList()));
    }
}

/// <summary>S-E8.2 in-transit visibility (never in ATP).</summary>
public sealed record ListInTransitQuery(Guid? StoreId) : IQuery<IReadOnlyList<InTransitResponse>>;
public sealed class ListInTransitQueryHandler : IRequestHandler<ListInTransitQuery, Result<IReadOnlyList<InTransitResponse>>>
{
    private readonly IStockBalanceRepository _balances;
    public ListInTransitQueryHandler(IStockBalanceRepository balances) => _balances = balances;
    public async Task<Result<IReadOnlyList<InTransitResponse>>> Handle(ListInTransitQuery q, CancellationToken ct)
    {
        var rows = await Paging.All(p => _balances.ListAsync(
            b => b.InTransitQty > 0 && (q.StoreId == null || b.StoreId == q.StoreId),
            new PaginationParams(p, 100), ct));
        return Result<IReadOnlyList<InTransitResponse>>.Success(rows
            .Select(b => new InTransitResponse(b.SkuId, b.StoreId, b.InTransitQty,
                b.PhysicalQty, b.Available())).ToList());
    }
}

/// <summary>S-E8.13 valuation snapshot for Reporting/Finance (K12/K52 input).</summary>
public sealed record GetValuationSnapshotQuery(Guid? StoreId) : IQuery<ValuationSnapshotResponse>;
public sealed class GetValuationSnapshotQueryHandler
    : IRequestHandler<GetValuationSnapshotQuery, Result<ValuationSnapshotResponse>>
{
    private readonly IStockValuationRepository _valuations;
    public GetValuationSnapshotQueryHandler(IStockValuationRepository valuations) => _valuations = valuations;
    public async Task<Result<ValuationSnapshotResponse>> Handle(GetValuationSnapshotQuery q, CancellationToken ct)
    {
        var rows = await Paging.All(p => _valuations.ListAsync(
            v => q.StoreId == null || v.StoreId == q.StoreId, new PaginationParams(p, 100), ct));
        return Result<ValuationSnapshotResponse>.Success(new ValuationSnapshotResponse(
            DateTimeOffset.UtcNow, rows.Count, rows.Sum(r => r.QtyOnHand),
            rows.Sum(r => r.TotalValue), rows.Select(ValuationResponse.From).ToList()));
    }
}
public sealed record ListCogsSnapshotsQuery(Guid? SkuId, Guid? StoreId)
    : IQuery<IReadOnlyList<CogsSnapshotResponse>>;
public sealed class ListCogsSnapshotsQueryHandler
    : IRequestHandler<ListCogsSnapshotsQuery, Result<IReadOnlyList<CogsSnapshotResponse>>>
{
    private readonly ICogsSnapshotRepository _cogs;
    public ListCogsSnapshotsQueryHandler(ICogsSnapshotRepository cogs) => _cogs = cogs;
    public async Task<Result<IReadOnlyList<CogsSnapshotResponse>>> Handle(ListCogsSnapshotsQuery q, CancellationToken ct)
    {
        var rows = await Paging.All(p => _cogs.ListAsync(
            c => (q.SkuId == null || c.SkuId == q.SkuId) && (q.StoreId == null || c.StoreId == q.StoreId),
            new PaginationParams(p, 100), ct));
        return Result<IReadOnlyList<CogsSnapshotResponse>>.Success(
            rows.OrderByDescending(r => r.CreatedAt).Select(CogsSnapshotResponse.From).ToList());
    }
}
public sealed record ListAllocationPoliciesQuery : IQuery<IReadOnlyList<AllocationPolicyResponse>>;
public sealed class ListAllocationPoliciesQueryHandler
    : IRequestHandler<ListAllocationPoliciesQuery, Result<IReadOnlyList<AllocationPolicyResponse>>>
{
    private readonly IAllocationPolicyRepository _policies;
    public ListAllocationPoliciesQueryHandler(IAllocationPolicyRepository policies) => _policies = policies;
    public async Task<Result<IReadOnlyList<AllocationPolicyResponse>>> Handle(ListAllocationPoliciesQuery q, CancellationToken ct)
    {
        var rows = await Paging.All(p => _policies.ListAsync(null, new PaginationParams(p, 100), ct));
        return Result<IReadOnlyList<AllocationPolicyResponse>>.Success(
            rows.Select(AllocationPolicyResponse.From).ToList());
    }
}

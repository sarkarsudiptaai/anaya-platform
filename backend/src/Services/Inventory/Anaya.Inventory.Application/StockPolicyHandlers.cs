using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application;

/// <summary>Slice 11 stock policies (S-E9.11).</summary>
public sealed record StockPolicyDto(Guid Id, Guid? SkuId, bool BatchTracked, bool SerialTracked,
    string PickPolicy, int ExpiryAlertDays, bool ExpiryBlockSale, bool RecallTraceEnabled, bool IsTenantDefault)
{
    public static StockPolicyDto From(SkuStockPolicy p) => new(p.Id, p.SkuId, p.BatchTracked, p.SerialTracked,
        p.PickPolicy, p.ExpiryAlertDays, p.ExpiryBlockSale, p.RecallTraceEnabled, p.SkuId is null);
    public static StockPolicyDto Default(Guid? skuId) => new(Guid.Empty, skuId, true, false, "FEFO", 30, true, true, true);
}
public sealed record PickCandidateDto(Guid BatchId, string BatchCode, DateOnly? ExpiryDate,
    DateOnly? ManufacturingDate, decimal AvailableQty, string Status);

public sealed record UpsertStockPolicyCommand(Guid? SkuId, bool BatchTracked, bool SerialTracked,
    string? PickPolicy, int ExpiryAlertDays, bool ExpiryBlockSale, bool RecallTraceEnabled)
    : ICommand<StockPolicyDto>;
public sealed record GetStockPolicyQuery(Guid? SkuId) : IQuery<StockPolicyDto>;
public sealed record ListStockPoliciesQuery() : IQuery<IReadOnlyList<StockPolicyDto>>;
public sealed record PickOrderQuery(Guid SkuId, Guid? StoreId) : IQuery<IReadOnlyList<PickCandidateDto>>;
public sealed record NearExpiryQuery(Guid? SkuId) : IQuery<IReadOnlyList<PickCandidateDto>>;
public sealed record ValidateStockSaleQuery(Guid SkuId, string? SerialNumber, Guid? BatchId) : IQuery<bool>;

public abstract class StockPolicyBase(IInventoryDbContext db)
{
    protected IInventoryDbContext Db => db;
    protected async Task<SkuStockPolicy?> EffectiveAsync(Guid? skuId, CancellationToken ct)
    {
        if (skuId is { } id)
        {
            var specific = await Db.SkuStockPolicies.FirstOrDefaultAsync(p => p.SkuId == id, ct);
            if (specific is not null) return specific;
        }
        return await Db.SkuStockPolicies.FirstOrDefaultAsync(p => p.SkuId == null, ct);
    }
    protected async Task<List<PickPolicyEngine.BatchCandidate>> CandidatesAsync(Guid? skuId, Guid? storeId, CancellationToken ct)
    {
        var batches = await Db.Batches.ToListAsync(ct);
        if (skuId is { } id) batches = batches.Where(b => b.SkuId == id).ToList();
        var balances = await Db.BatchBalances.ToListAsync(ct);
        if (storeId is { } store) balances = balances.Where(b => b.StoreId == store).ToList();
        return batches.Select(b => new PickPolicyEngine.BatchCandidate(b.Id, b.BatchCode, b.ExpiryDate,
            b.ManufacturingDate,
            balances.Where(x => x.BatchId == b.Id).Sum(x => x.AvailableQty), b.Status)).ToList();
    }
    protected static PickCandidateDto ToDto(PickPolicyEngine.BatchCandidate c) =>
        new(c.BatchId, c.BatchCode, c.ExpiryDate, c.ManufacturingDate, c.AvailableQty, c.Status);
}

public sealed class UpsertStockPolicyHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<UpsertStockPolicyCommand, Result<StockPolicyDto>>
{
    public async Task<Result<StockPolicyDto>> Handle(UpsertStockPolicyCommand cmd, CancellationToken ct)
    {
        var created = SkuStockPolicy.Create(cmd.SkuId, cmd.BatchTracked, cmd.SerialTracked, cmd.PickPolicy,
            cmd.ExpiryAlertDays, cmd.ExpiryBlockSale, cmd.RecallTraceEnabled);
        if (created.IsFailure) return Result<StockPolicyDto>.Failure(created.Error!);
        var existing = await Db.SkuStockPolicies.FirstOrDefaultAsync(p => p.SkuId == cmd.SkuId, ct);
        if (existing is null) { existing = created.Value!; Db.SkuStockPolicies.Add(existing); }
        else existing.UpdateFrom(created.Value!);
        await Db.SaveChangesAsync(ct);
        return Result<StockPolicyDto>.Success(StockPolicyDto.From(existing));
    }
}

public sealed class GetStockPolicyHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<GetStockPolicyQuery, Result<StockPolicyDto>>
{
    public async Task<Result<StockPolicyDto>> Handle(GetStockPolicyQuery q, CancellationToken ct)
    {
        var policy = await EffectiveAsync(q.SkuId, ct);
        return Result<StockPolicyDto>.Success(policy is null
            ? StockPolicyDto.Default(q.SkuId) : StockPolicyDto.From(policy));
    }
}

public sealed class ListStockPoliciesHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<ListStockPoliciesQuery, Result<IReadOnlyList<StockPolicyDto>>>
{
    public async Task<Result<IReadOnlyList<StockPolicyDto>>> Handle(ListStockPoliciesQuery q, CancellationToken ct)
    {
        var rows = await Db.SkuStockPolicies.ToListAsync(ct);
        return Result<IReadOnlyList<StockPolicyDto>>.Success(rows.Select(StockPolicyDto.From).ToList());
    }
}

public sealed class PickOrderHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<PickOrderQuery, Result<IReadOnlyList<PickCandidateDto>>>
{
    public async Task<Result<IReadOnlyList<PickCandidateDto>>> Handle(PickOrderQuery q, CancellationToken ct)
    {
        var policy = await EffectiveAsync(q.SkuId, ct);
        var candidates = await CandidatesAsync(q.SkuId, q.StoreId, ct);
        var ordered = PickPolicyEngine.Order(candidates, policy?.PickPolicy ?? "FEFO",
            DateOnly.FromDateTime(DateTime.UtcNow));
        return Result<IReadOnlyList<PickCandidateDto>>.Success(ordered.Select(ToDto).ToList());
    }
}

public sealed class NearExpiryHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<NearExpiryQuery, Result<IReadOnlyList<PickCandidateDto>>>
{
    public async Task<Result<IReadOnlyList<PickCandidateDto>>> Handle(NearExpiryQuery q, CancellationToken ct)
    {
        var policy = await EffectiveAsync(q.SkuId, ct);
        var candidates = await CandidatesAsync(q.SkuId, null, ct);
        var near = PickPolicyEngine.NearExpiry(candidates, policy?.ExpiryAlertDays ?? 30,
            DateOnly.FromDateTime(DateTime.UtcNow));
        return Result<IReadOnlyList<PickCandidateDto>>.Success(near.Select(ToDto).ToList());
    }
}

public sealed class ValidateStockSaleHandler(IInventoryDbContext db)
    : StockPolicyBase(db), IRequestHandler<ValidateStockSaleQuery, Result<bool>>
{
    public async Task<Result<bool>> Handle(ValidateStockSaleQuery q, CancellationToken ct)
    {
        var policy = await EffectiveAsync(q.SkuId, ct)
            ?? SkuStockPolicy.Create(q.SkuId, true, false, "FEFO", 30, true, true).Value!;
        Batch? batch = null;
        if (q.BatchId is { } batchId)
            batch = await Db.Batches.FirstOrDefaultAsync(b => b.Id == batchId && b.SkuId == q.SkuId, ct);
        if (batch is not null && batch.Status != Batch.Active)
            return Result<bool>.Failure(Errors.Validation($"Batch {batch.BatchCode} is {batch.Status}; sale blocked."));
        var r = policy.ValidateSale(q.SerialNumber, batch?.ExpiryDate, batch is not null,
            DateOnly.FromDateTime(DateTime.UtcNow));
        return r.IsFailure ? Result<bool>.Failure(r.Error!) : Result<bool>.Success(true);
    }
}

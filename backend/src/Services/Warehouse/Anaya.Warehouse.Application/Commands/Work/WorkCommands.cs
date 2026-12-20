using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;
using FluentValidation;
using MediatR;
namespace Anaya.Warehouse.Application.Commands.Work;

internal static class WorkHelpers
{
    public static async Task<List<T>> All<T>(Func<int, Task<PagedResult<T>>> fetch)
    {
        var all = new List<T>(); var page = 1;
        while (true)
        {
            var r = await fetch(page); all.AddRange(r.Items);
            if (all.Count >= r.Total || r.Items.Count == 0) break;
            page++;
        }
        return all;
    }
    /// <summary>Location suggestion: same-SKU location first (consolidation),
    /// else location with most free capacity, else first location.</summary>
    public static (Guid? LocationId, string Reason) Suggest(Guid skuId,
        IReadOnlyList<StorageLocation> locations, IReadOnlyList<LocationBalance> balances)
    {
        if (locations.Count == 0) return (null, "No storage locations in warehouse; create one first.");
        var sameSku = balances.Where(b => b.SkuId == skuId && b.Qty > 0)
            .OrderByDescending(b => b.Qty).FirstOrDefault();
        if (sameSku is not null) return (sameSku.LocationId, "Consolidate with existing SKU location.");
        var best = locations.OrderByDescending(l => (l.Capacity ?? 0)
            - balances.Where(b => b.LocationId == l.Id).Sum(b => b.Qty)).First();
        return (best.Id, "Most free capacity.");
    }
}

/// <summary>S-E8.11: GRN → putaway work draft with suggested locations.
/// Caller supplies GRN lines (event consumer deferred: store→warehouse
/// mapping for GRN store is not frozen).</summary>
public sealed record GeneratePutawayWorkCommand(GeneratePutawayWorkRequest Request)
    : ICommand<GenerateWorkResponse>;
public sealed class GeneratePutawayWorkCommandValidator : AbstractValidator<GeneratePutawayWorkCommand>
{
    public GeneratePutawayWorkCommandValidator()
    {
        RuleFor(x => x.Request.GrnId).NotEmpty();
        RuleFor(x => x.Request.WarehouseId).NotEmpty();
        RuleFor(x => x.Request.Lines).NotEmpty();
    }
}
public sealed class GeneratePutawayWorkCommandHandler
    : IRequestHandler<GeneratePutawayWorkCommand, Result<GenerateWorkResponse>>
{
    private readonly IPutawayRepository _putaways;
    private readonly IPutawayLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly ILocationBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    public GeneratePutawayWorkCommandHandler(IPutawayRepository putaways,
        IPutawayLineRepository lines, IStorageLocationRepository locations,
        ILocationBalanceRepository balances, IUnitOfWork uow)
    { _putaways = putaways; _lines = lines; _locations = locations; _balances = balances; _uow = uow; }
    public async Task<Result<GenerateWorkResponse>> Handle(GeneratePutawayWorkCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (await _putaways.ExistsAsync(p => p.GrnId == r.GrnId, ct))
            return Result<GenerateWorkResponse>.Failure(Errors.Conflict(
                "Putaway work already generated for this GRN."));
        var locations = await WorkHelpers.All(p => _locations.ListAsync(
            l => l.WarehouseId == r.WarehouseId, new PaginationParams(p, 100), ct));
        var balances = await WorkHelpers.All(p => _balances.ListAsync(
            b => b.WarehouseId == r.WarehouseId, new PaginationParams(p, 100), ct));
        var created = Putaway.Create(r.GrnId, r.WarehouseId, DateOnly.FromDateTime(DateTime.UtcNow));
        if (created.IsFailure) return Result<GenerateWorkResponse>.Failure(created.Error!);
        _putaways.Add(created.Value!);
        var results = new List<GenerateWorkLineResult>();
        foreach (var line in r.Lines)
        {
            var (loc, reason) = WorkHelpers.Suggest(line.SkuId, locations, balances);
            results.Add(new GenerateWorkLineResult(line.SkuId, line.Qty, loc, reason));
            if (loc.HasValue)
            {
                var pl = PutawayLine.Create(created.Value!.Id, line.SkuId, loc!.Value, line.Qty);
                if (pl.IsFailure) return Result<GenerateWorkResponse>.Failure(pl.Error!);
                _lines.Add(pl.Value!);
            }
        }
        await _uow.SaveChangesAsync(ct);
        return Result<GenerateWorkResponse>.Success(
            new GenerateWorkResponse(created.Value!.Id, "PUTAWAY", results));
    }
}

/// <summary>S-E8.11: order/allocation → pick work draft (lines carry ordered qty).</summary>
public sealed record GeneratePickWorkCommand(GeneratePickWorkRequest Request)
    : ICommand<GenerateWorkResponse>;
public sealed class GeneratePickWorkCommandValidator : AbstractValidator<GeneratePickWorkCommand>
{
    public GeneratePickWorkCommandValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.WarehouseId).NotEmpty();
        RuleFor(x => x.Request.Lines).NotEmpty();
    }
}
public sealed class GeneratePickWorkCommandHandler
    : IRequestHandler<GeneratePickWorkCommand, Result<GenerateWorkResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly ILocationBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    public GeneratePickWorkCommandHandler(IPickRepository picks, IPickLineRepository lines,
        IStorageLocationRepository locations, ILocationBalanceRepository balances, IUnitOfWork uow)
    { _picks = picks; _lines = lines; _locations = locations; _balances = balances; _uow = uow; }
    public async Task<Result<GenerateWorkResponse>> Handle(GeneratePickWorkCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var locations = await WorkHelpers.All(p => _locations.ListAsync(
            l => l.WarehouseId == r.WarehouseId, new PaginationParams(p, 100), ct));
        var balances = await WorkHelpers.All(p => _balances.ListAsync(
            b => b.WarehouseId == r.WarehouseId, new PaginationParams(p, 100), ct));
        var created = Pick.Create(r.OrderId, r.WarehouseId, null);
        if (created.IsFailure) return Result<GenerateWorkResponse>.Failure(created.Error!);
        _picks.Add(created.Value!);
        var results = new List<GenerateWorkLineResult>();
        foreach (var line in r.Lines)
        {
            // Pick from location holding most of the SKU; fallback suggestion.
            var holder = balances.Where(b => b.SkuId == line.SkuId && b.Qty > 0)
                .OrderByDescending(b => b.Qty).FirstOrDefault();
            var (loc, reason) = holder is not null
                ? (holder.LocationId, $"Location holds {holder.Qty}.")
                : WorkHelpers.Suggest(line.SkuId, locations, balances);
            results.Add(new GenerateWorkLineResult(line.SkuId, line.Qty, loc, reason));
            if (loc.HasValue)
            {
                // Ordered qty recorded; picked starts at 0 via scan — line is
                // created on first scan in scan flow, so here we only record
                // suggestion when no stock holder exists.
                if (holder is not null)
                {
                    var pl = PickLine.Create(created.Value!.Id, line.SkuId, loc!.Value,
                        Math.Min(line.Qty, holder.Qty), line.Qty);
                    if (pl.IsFailure) return Result<GenerateWorkResponse>.Failure(pl.Error!);
                    _lines.Add(pl.Value!);
                }
            }
        }
        await _uow.SaveChangesAsync(ct);
        return Result<GenerateWorkResponse>.Success(
            new GenerateWorkResponse(created.Value!.Id, "PICK", results));
    }
}

public sealed record ListLocationBalancesQuery(Guid WarehouseId, Guid? SkuId, decimal? StorePhysicalQty)
    : IQuery<LocationReconciliationResponse>;
public sealed class ListLocationBalancesQueryHandler
    : IRequestHandler<ListLocationBalancesQuery, Result<LocationReconciliationResponse>>
{
    private readonly ILocationBalanceRepository _balances;
    public ListLocationBalancesQueryHandler(ILocationBalanceRepository balances) => _balances = balances;
    public async Task<Result<LocationReconciliationResponse>> Handle(
        ListLocationBalancesQuery q, CancellationToken ct)
    {
        var rows = await WorkHelpers.All(p => _balances.ListAsync(
            b => b.WarehouseId == q.WarehouseId && (q.SkuId == null || b.SkuId == q.SkuId),
            new PaginationParams(p, 100), ct));
        var total = rows.Sum(r => r.Qty);
        return Result<LocationReconciliationResponse>.Success(new(
            q.WarehouseId, q.SkuId ?? Guid.Empty, total, q.StorePhysicalQty,
            q.StorePhysicalQty.HasValue ? total - q.StorePhysicalQty.Value : null,
            rows.Select(LocationBalanceResponse.From).ToList()));
    }
}
public sealed record ListShortPickExceptionsQuery(string? Status)
    : IQuery<IReadOnlyList<ShortPickExceptionResponse>>;
public sealed class ListShortPickExceptionsQueryHandler
    : IRequestHandler<ListShortPickExceptionsQuery, Result<IReadOnlyList<ShortPickExceptionResponse>>>
{
    private readonly IShortPickExceptionRepository _exceptions;
    public ListShortPickExceptionsQueryHandler(IShortPickExceptionRepository e) => _exceptions = e;
    public async Task<Result<IReadOnlyList<ShortPickExceptionResponse>>> Handle(
        ListShortPickExceptionsQuery q, CancellationToken ct)
    {
        var rows = await WorkHelpers.All(p => _exceptions.ListAsync(
            e => q.Status == null || e.Status == q.Status, new PaginationParams(p, 100), ct));
        return Result<IReadOnlyList<ShortPickExceptionResponse>>.Success(
            rows.Select(ShortPickExceptionResponse.From).ToList());
    }
}
public sealed record ResolveShortPickExceptionCommand(Guid Id, string Resolution)
    : ICommand<ShortPickExceptionResponse>;
public sealed class ResolveShortPickExceptionCommandHandler
    : IRequestHandler<ResolveShortPickExceptionCommand, Result<ShortPickExceptionResponse>>
{
    private readonly IShortPickExceptionRepository _exceptions;
    private readonly IUnitOfWork _uow;
    public ResolveShortPickExceptionCommandHandler(IShortPickExceptionRepository e, IUnitOfWork uow)
    { _exceptions = e; _uow = uow; }
    public async Task<Result<ShortPickExceptionResponse>> Handle(
        ResolveShortPickExceptionCommand cmd, CancellationToken ct)
    {
        var ex = await _exceptions.GetByIdAsync(cmd.Id, ct);
        if (ex is null) return Result<ShortPickExceptionResponse>.Failure(Errors.NotFound("ShortPickException"));
        var resolved = ex.Resolve(cmd.Resolution);
        if (resolved.IsFailure) return Result<ShortPickExceptionResponse>.Failure(resolved.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<ShortPickExceptionResponse>.Success(ShortPickExceptionResponse.From(ex));
    }
}

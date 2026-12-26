using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application;

/// <summary>
/// Slice A: (1) synchronous POS ATP pre-check for a whole basket, and
/// (2) synchronous storefront reservation closing the last-unit race.
/// The sale/order itself still completes through the existing event legs;
/// these are read/hold operations only. ATP is the governed formula
/// Physical − Reserved − Allocated − Quarantined; a pre-check is advisory
/// (stock can move after it) — the reservation is the atomic hold.
/// </summary>
public sealed record AtpCheckLineRequest(Guid SkuId, decimal Qty);
public sealed record AtpCheckRequest(Guid StoreId,
    IReadOnlyList<AtpCheckLineRequest>? Lines);
public sealed record AtpCheckLineResponse(Guid SkuId, decimal RequestedQty,
    decimal Atp, bool Sufficient, decimal Shortfall);
public sealed record AtpCheckResponse(Guid StoreId, bool AllSufficient,
    IReadOnlyList<AtpCheckLineResponse> Lines);

public sealed record CheckAtpCommand(AtpCheckRequest Request)
    : ICommand<AtpCheckResponse>;

public sealed class CheckAtpCommandHandler(IInventoryDbContext db)
    : IRequestHandler<CheckAtpCommand, Result<AtpCheckResponse>>
{
    public async Task<Result<AtpCheckResponse>> Handle(
        CheckAtpCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (r.StoreId == Guid.Empty || r.Lines is null || r.Lines.Count == 0
            || r.Lines.Count > 100)
            return Result<AtpCheckResponse>.Failure(Errors.Validation(
                "storeId and 1-100 lines are required."));
        if (r.Lines.Any(l => l.SkuId == Guid.Empty || l.Qty <= 0))
            return Result<AtpCheckResponse>.Failure(Errors.Validation(
                "Each line needs a skuId and qty > 0."));
        var merged = r.Lines.GroupBy(l => l.SkuId)
            .Select(g => new AtpCheckLineRequest(g.Key, g.Sum(l => l.Qty)))
            .ToList();
        var ids = merged.Select(l => l.SkuId).ToList();
        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => b.StoreId == r.StoreId && ids.Contains(b.SkuId))
            .ToListAsync(ct);
        var bySku = balances.ToDictionary(b => b.SkuId);
        var lines = merged.Select(l =>
        {
            var atp = bySku.TryGetValue(l.SkuId, out var b)
                ? Math.Max(0m, b.Available()) : 0m;
            return new AtpCheckLineResponse(l.SkuId, l.Qty, atp,
                l.Qty <= atp, Math.Max(0m, l.Qty - atp));
        }).ToList();
        return Result<AtpCheckResponse>.Success(new AtpCheckResponse(
            r.StoreId, lines.All(l => l.Sufficient), lines));
    }
}

// ------------------------------------------------- synchronous reserve

public sealed record StorefrontReserveLineRequest(Guid SkuId, decimal Qty);
public sealed record StorefrontReserveRequest(Guid TenantId, Guid StoreId,
    Guid SourceId, IReadOnlyList<StorefrontReserveLineRequest>? Lines);
public sealed record StorefrontReserveLineResponse(Guid SkuId, decimal Qty,
    Guid ReservationId, decimal AtpAfter);
public sealed record StorefrontReserveResponse(Guid SourceId, bool Reserved,
    bool IdempotentReplay, IReadOnlyList<StorefrontReserveLineResponse> Lines);

public sealed record ReserveStorefrontStockCommand(StorefrontReserveRequest Request)
    : ICommand<StorefrontReserveResponse>;

/// <summary>
/// Atomic check-and-hold: every line is validated against ATP before any
/// hold is taken, holds + outbox commit in one SaveChanges, and the
/// balance Version token makes a concurrent last-unit reserve conflict
/// instead of overselling. Idempotent by SourceId (the order id Orders
/// pre-generates): a replay returns the existing holds; the later
/// OrderConfirmed leg then no-ops (see OrderConfirmedHandler).
/// </summary>
public sealed class ReserveStorefrontStockCommandHandler(
    IInventoryDbContext db, IOutboxWriter outbox)
    : IRequestHandler<ReserveStorefrontStockCommand,
        Result<StorefrontReserveResponse>>
{
    public async Task<Result<StorefrontReserveResponse>> Handle(
        ReserveStorefrontStockCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (r.TenantId == Guid.Empty || r.StoreId == Guid.Empty
            || r.SourceId == Guid.Empty || r.Lines is null
            || r.Lines.Count == 0 || r.Lines.Count > 50)
            return Fail("tenantId, storeId, sourceId and 1-50 lines are required.");
        if (r.Lines.Any(l => l.SkuId == Guid.Empty || l.Qty <= 0))
            return Fail("Each line needs a skuId and qty > 0.");
        var merged = r.Lines.GroupBy(l => l.SkuId)
            .Select(g => new StorefrontReserveLineRequest(g.Key, g.Sum(l => l.Qty)))
            .ToList();

        var existing = await db.StockReservations
            .Where(x => x.TenantId == r.TenantId
                && x.SourceType == StockReservation.B2B
                && x.SourceId == r.SourceId
                && x.Status == StockReservation.Active)
            .ToListAsync(ct);
        if (existing.Count > 0)
        {
            var matches = existing.Count == merged.Count && merged.All(l =>
                existing.Any(e => e.SkuId == l.SkuId && e.StoreId == r.StoreId
                    && e.RemainingQty == l.Qty));
            if (!matches)
                return Result<StorefrontReserveResponse>.Failure(
                    Errors.Conflict(
                        "A different reservation already exists for this sourceId."));
            return Result<StorefrontReserveResponse>.Success(
                new StorefrontReserveResponse(r.SourceId, true, true,
                    existing.Select(e => new StorefrontReserveLineResponse(
                        e.SkuId, e.RemainingQty, e.Id, 0m)).ToList()));
        }

        var ids = merged.Select(l => l.SkuId).ToList();
        var balances = await db.StockBalances
            .Where(b => b.StoreId == r.StoreId && ids.Contains(b.SkuId))
            .ToListAsync(ct);
        var bySku = balances.ToDictionary(b => b.SkuId);
        foreach (var line in merged)
        {
            var atp = bySku.TryGetValue(line.SkuId, out var b)
                ? b.Available() : 0m;
            if (line.Qty > atp)
                return Result<StorefrontReserveResponse>.Failure(
                    Errors.Conflict(
                        $"Insufficient stock for SKU {line.SkuId}: " +
                        $"requested {line.Qty}, available {Math.Max(0m, atp)}."));
        }

        var now = DateTimeOffset.UtcNow;
        var responseLines = new List<StorefrontReserveLineResponse>();
        foreach (var line in merged)
        {
            var balance = bySku[line.SkuId];
            var held = balance.Reserve(line.Qty);
            if (held.IsFailure)
                return Result<StorefrontReserveResponse>.Failure(held.Error!);
            var created = StockReservation.Create(line.SkuId, r.StoreId,
                StockReservation.B2B, r.SourceId, line.Qty,
                now + StockReservation.DefaultTtl(StockReservation.B2B));
            if (created.IsFailure)
                return Result<StorefrontReserveResponse>.Failure(created.Error!);
            var reservation = created.Value!;
            reservation.TenantId = r.TenantId;
            reservation.CreatedAt = now;
            reservation.UpdatedAt = now;
            db.StockReservations.Add(reservation);
            await outbox.AddAsync("StockReservation", reservation.Id,
                nameof(InventoryReservationCreated),
                new InventoryReservationCreated(r.TenantId, reservation.Id,
                    line.SkuId, r.StoreId, StockReservation.B2B, r.SourceId,
                    line.Qty, now), ct);
            responseLines.Add(new StorefrontReserveLineResponse(
                line.SkuId, line.Qty, reservation.Id,
                Math.Max(0m, balance.Available())));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Concurrent reserve took the last unit (balance Version token).
            return Result<StorefrontReserveResponse>.Failure(Errors.Conflict(
                "Stock changed concurrently; the last unit may be gone. Retry."));
        }
        return Result<StorefrontReserveResponse>.Success(
            new StorefrontReserveResponse(r.SourceId, true, false, responseLines));

        static Result<StorefrontReserveResponse> Fail(string message) =>
            Result<StorefrontReserveResponse>.Failure(Errors.Validation(message));
    }
}

public sealed record ReleaseStorefrontReserveRequest(Guid TenantId);
public sealed record ReleaseStorefrontStockCommand(Guid SourceId, Guid TenantId)
    : ICommand<bool>;

/// <summary>Compensation release when Orders reserved synchronously but
/// then failed to place the order. Idempotent: no active hold = success.</summary>
public sealed class ReleaseStorefrontStockCommandHandler(IInventoryDbContext db)
    : IRequestHandler<ReleaseStorefrontStockCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(
        ReleaseStorefrontStockCommand cmd, CancellationToken ct)
    {
        var active = await db.StockReservations
            .Where(x => x.TenantId == cmd.TenantId
                && x.SourceType == StockReservation.B2B
                && x.SourceId == cmd.SourceId
                && x.Status == StockReservation.Active)
            .ToListAsync(ct);
        foreach (var reservation in active)
        {
            var balance = await db.StockBalances.FirstOrDefaultAsync(
                b => b.SkuId == reservation.SkuId
                    && b.StoreId == reservation.StoreId, ct);
            if (balance is not null && reservation.RemainingQty > 0)
            {
                var lifted = balance.ReleaseReserved(reservation.RemainingQty);
                if (lifted.IsFailure)
                    return Result<bool>.Failure(lifted.Error!);
            }
            var released = reservation.Release();
            if (released.IsFailure)
                return Result<bool>.Failure(released.Error!);
        }
        await db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

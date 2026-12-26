using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application;

// Slice C serial register handlers (DbContext-direct, like StockPolicy).
public sealed record SerialUnitDto(Guid Id, Guid SkuId, string SerialNumber,
    Guid? StoreId, Guid? BatchId, Guid? LocationId, string Status,
    string? Reference, DateTimeOffset UpdatedAt)
{
    public static SerialUnitDto From(SerialUnit e) => new(e.Id, e.SkuId,
        e.SerialNumber, e.StoreId, e.BatchId, e.LocationId, e.Status,
        e.Reference, e.UpdatedAt);
}

public sealed record ListSerialUnitsQuery(string? Search, string? Status,
    Guid? SkuId, Guid? StoreId, int Page = 1, int PageSize = 50)
    : IQuery<PagedResult<SerialUnitDto>>;
public sealed record RegisterSerialUnitCommand(Guid SkuId, string SerialNumber,
    Guid? StoreId, Guid? BatchId, Guid? LocationId, string? Reference)
    : ICommand<SerialUnitDto>;
public sealed record TransitionSerialUnitCommand(Guid Id, string Status,
    Guid? StoreId, Guid? LocationId, string? Reference) : ICommand<SerialUnitDto>;
public sealed record GetSerialUnitQuery(string SerialNumber) : IQuery<SerialUnitDto>;

public sealed class SerialUnitHandlers(IInventoryDbContext db, ITenantProvider tenant) :
    IRequestHandler<ListSerialUnitsQuery, Result<PagedResult<SerialUnitDto>>>,
    IRequestHandler<RegisterSerialUnitCommand, Result<SerialUnitDto>>,
    IRequestHandler<TransitionSerialUnitCommand, Result<SerialUnitDto>>,
    IRequestHandler<GetSerialUnitQuery, Result<SerialUnitDto>>
{
    public async Task<Result<PagedResult<SerialUnitDto>>> Handle(
        ListSerialUnitsQuery q, CancellationToken ct)
    {
        var query = db.SerialUnits.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var needle = q.Search.Trim().ToUpperInvariant();
            query = query.Where(s => s.SerialNumber.Contains(needle));
        }
        if (!string.IsNullOrWhiteSpace(q.Status))
            query = query.Where(s => s.Status == q.Status.Trim().ToUpperInvariant());
        if (q.SkuId.HasValue) query = query.Where(s => s.SkuId == q.SkuId);
        if (q.StoreId.HasValue) query = query.Where(s => s.StoreId == q.StoreId);
        var total = await query.CountAsync(ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var items = await query.OrderByDescending(s => s.UpdatedAt)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return Result<PagedResult<SerialUnitDto>>.Success(new PagedResult<SerialUnitDto>(
            items.Select(SerialUnitDto.From).ToList(), page, size, total));
    }

    public async Task<Result<SerialUnitDto>> Handle(
        RegisterSerialUnitCommand cmd, CancellationToken ct)
    {
        var created = SerialUnit.Create(cmd.SkuId, cmd.SerialNumber, cmd.StoreId,
            cmd.BatchId, cmd.LocationId, cmd.Reference);
        if (created.IsFailure) return Result<SerialUnitDto>.Failure(created.Error!);
        var unit = created.Value!;
        if (await db.SerialUnits.AnyAsync(s => s.SerialNumber == unit.SerialNumber, ct))
            return Result<SerialUnitDto>.Failure(Errors.Conflict(
                $"Serial {unit.SerialNumber} is already registered."));
        unit.TenantId = tenant.TenantId;
        db.SerialUnits.Add(unit);
        await db.SaveChangesAsync(ct);
        return Result<SerialUnitDto>.Success(SerialUnitDto.From(unit));
    }

    public async Task<Result<SerialUnitDto>> Handle(
        TransitionSerialUnitCommand cmd, CancellationToken ct)
    {
        var unit = await db.SerialUnits.FirstOrDefaultAsync(s => s.Id == cmd.Id, ct);
        if (unit is null) return Result<SerialUnitDto>.Failure(Errors.NotFound("SerialUnit"));
        var moved = unit.Transition(cmd.Status, cmd.StoreId, cmd.LocationId, cmd.Reference);
        if (moved.IsFailure) return Result<SerialUnitDto>.Failure(moved.Error!);
        await db.SaveChangesAsync(ct);
        return Result<SerialUnitDto>.Success(SerialUnitDto.From(unit));
    }

    public async Task<Result<SerialUnitDto>> Handle(
        GetSerialUnitQuery q, CancellationToken ct)
    {
        var needle = (q.SerialNumber ?? string.Empty).Trim().ToUpperInvariant();
        var unit = await db.SerialUnits.FirstOrDefaultAsync(
            s => s.SerialNumber == needle, ct);
        return unit is null
            ? Result<SerialUnitDto>.Failure(Errors.NotFound("SerialUnit"))
            : Result<SerialUnitDto>.Success(SerialUnitDto.From(unit));
    }
}

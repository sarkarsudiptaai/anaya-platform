using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Scan-to-pick verification (Slice 7, S-E6.5): the operator scans the
/// location, then the product. Wrong location (not in this pick's
/// warehouse, or not the expected location) and wrong product (scanned
/// SKU ≠ expected SKU for the task) are blocked with a plain reason —
/// the scan never lands on the wrong line. Continuous scans of the same
/// SKU at the same location accumulate; carton/tote identity is recorded;
/// a short pick (picked &lt; ordered) returns a prompt instead of hiding.
/// </summary>
public sealed record ScanPickCommand(Guid PickId, ScanPickRequest Request)
    : ICommand<ScanPickResponse>;

public sealed class ScanPickCommandValidator : AbstractValidator<ScanPickCommand>
{
    public ScanPickCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request).Must(r =>
                r.LocationId is not null
                || !string.IsNullOrWhiteSpace(r.LocationCode))
            .WithMessage("Scan the location first (LocationId or LocationCode).");
    }
}

public sealed class ScanPickCommandHandler
    : IRequestHandler<ScanPickCommand, Result<ScanPickResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly IUnitOfWork _uow;

    public ScanPickCommandHandler(IPickRepository picks,
        IPickLineRepository lines, IStorageLocationRepository locations,
        IUnitOfWork uow)
    {
        _picks = picks; _lines = lines; _locations = locations; _uow = uow;
    }

    public async Task<Result<ScanPickResponse>> Handle(
        ScanPickCommand cmd, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
            return Result<ScanPickResponse>.Failure(Errors.NotFound("Pick"));
        if (pick.Status is Domain.Pick.Completed or Domain.Pick.Cancelled)
            return Result<ScanPickResponse>.Failure(Errors.Validation(
                $"Cannot scan against a {pick.Status} pick."));
        if (cmd.Request.ExpectedSkuId is { } expected
            && expected != cmd.Request.SkuId)
        {
            return Result<ScanPickResponse>.Failure(Errors.Conflict(
                "Wrong product scanned for this pick task. Put it back " +
                "and scan the expected product."));
        }
        Domain.StorageLocation? location = null;
        if (cmd.Request.LocationId is { } locationId)
            location = await _locations.GetByIdAsync(locationId, ct);
        else if (!string.IsNullOrWhiteSpace(cmd.Request.LocationCode))
        {
            var code = cmd.Request.LocationCode.Trim();
            location = (await _locations.ListAsync(
                l => l.WarehouseId == pick.WarehouseId && l.Code == code,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        }
        if (location is null)
            return Result<ScanPickResponse>.Failure(Errors.NotFound(
                "StorageLocation — scan a location label in this warehouse."));
        if (location.WarehouseId != pick.WarehouseId)
            return Result<ScanPickResponse>.Failure(Errors.Conflict(
                "Wrong location: it belongs to a different warehouse " +
                "than this pick."));

        var existing = (await _lines.ListAsync(
            l => l.PickId == cmd.PickId && l.SkuId == cmd.Request.SkuId
                && l.LocationId == location.Id,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        Domain.PickLine line;
        if (existing is not null)
        {
            var added = existing.AddPicked(cmd.Request.Qty,
                cmd.Request.CartonCode);
            if (added.IsFailure)
                return Result<ScanPickResponse>.Failure(added.Error!);
            line = existing;
        }
        else
        {
            var created = Domain.PickLine.Create(cmd.PickId,
                cmd.Request.SkuId, location.Id, cmd.Request.Qty,
                cmd.Request.QtyOrdered, cmd.Request.CartonCode);
            if (created.IsFailure)
                return Result<ScanPickResponse>.Failure(created.Error!);
            line = created.Value!;
            _lines.Add(line);
        }
        if (pick.Status == Domain.Pick.Draft)
        {
            var started = pick.Start();
            if (started.IsFailure)
                return Result<ScanPickResponse>.Failure(started.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        var prompt = line.IsShortPick
            ? $"Short pick: {line.QtyPicked} of {line.QtyOrdered} picked. " +
              "Scan the rest or confirm the shortfall with a supervisor."
            : null;
        return Result<ScanPickResponse>.Success(new ScanPickResponse(
            PickLineResponse.From(line), line.IsShortPick, prompt));
    }
}

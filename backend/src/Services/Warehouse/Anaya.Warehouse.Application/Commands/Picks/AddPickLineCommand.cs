using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Adds a line to a pick: one SKU, the location it was picked from, and how
/// much was picked. Allowed while the pick is DRAFT or IN_PROGRESS. The
/// location must exist and belong to the pick's warehouse. No outbox event:
/// lines are internal until the pick completes.
/// </summary>
public sealed record AddPickLineCommand(Guid PickId, AddPickLineRequest Request)
    : ICommand<PickLineResponse>;

public sealed class AddPickLineCommandValidator : AbstractValidator<AddPickLineCommand>
{
    public AddPickLineCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.LocationId).NotEmpty();
        RuleFor(x => x.Request.QtyPicked).GreaterThan(0);
    }
}

public sealed class AddPickLineCommandHandler
    : IRequestHandler<AddPickLineCommand, Result<PickLineResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly IUnitOfWork _uow;

    public AddPickLineCommandHandler(IPickRepository picks, IPickLineRepository lines,
        IStorageLocationRepository locations, IUnitOfWork uow)
    {
        _picks = picks;
        _lines = lines;
        _locations = locations;
        _uow = uow;
    }

    public async Task<Result<PickLineResponse>> Handle(AddPickLineCommand cmd,
        CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
        {
            return Result<PickLineResponse>.Failure(Errors.NotFound("Pick"));
        }

        if (pick.Status is Domain.Pick.Completed or Domain.Pick.Cancelled)
        {
            return Result<PickLineResponse>.Failure(Errors.Validation(
                $"Lines cannot be added to a {pick.Status} pick."));
        }

        var location = await _locations.GetByIdAsync(cmd.Request.LocationId, ct);
        if (location is null)
        {
            return Result<PickLineResponse>.Failure(Errors.NotFound("StorageLocation"));
        }

        if (location.WarehouseId != pick.WarehouseId)
        {
            return Result<PickLineResponse>.Failure(Errors.Validation(
                "The storage location belongs to a different warehouse than this pick."));
        }

        var created = Domain.PickLine.Create(cmd.PickId, cmd.Request.SkuId,
            cmd.Request.LocationId, cmd.Request.QtyPicked);
        if (created.IsFailure)
        {
            return Result<PickLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<PickLineResponse>.Success(PickLineResponse.From(line));
    }
}

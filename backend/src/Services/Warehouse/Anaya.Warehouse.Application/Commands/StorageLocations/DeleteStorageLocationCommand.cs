using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StorageLocations;

/// <summary>
/// Deletes a storage location. Guarded: a location referenced by any putaway
/// or pick line returns 409 — the lines are the record of where stock went
/// or came from, and deleting the location would orphan them.
/// </summary>
public sealed record DeleteStorageLocationCommand(Guid StorageLocationId) : ICommand;

public sealed class DeleteStorageLocationCommandValidator
    : AbstractValidator<DeleteStorageLocationCommand>
{
    public DeleteStorageLocationCommandValidator()
    {
        RuleFor(x => x.StorageLocationId).NotEmpty();
    }
}

public sealed class DeleteStorageLocationCommandHandler
    : IRequestHandler<DeleteStorageLocationCommand, Result>
{
    private readonly IStorageLocationRepository _locations;
    private readonly IPutawayLineRepository _putawayLines;
    private readonly IPickLineRepository _pickLines;
    private readonly IUnitOfWork _uow;

    public DeleteStorageLocationCommandHandler(IStorageLocationRepository locations,
        IPutawayLineRepository putawayLines, IPickLineRepository pickLines, IUnitOfWork uow)
    {
        _locations = locations;
        _putawayLines = putawayLines;
        _pickLines = pickLines;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteStorageLocationCommand cmd, CancellationToken ct)
    {
        var location = await _locations.GetByIdAsync(cmd.StorageLocationId, ct);
        if (location is null)
        {
            return Result.Failure(Errors.NotFound("StorageLocation"));
        }

        if (await _putawayLines.ExistsAsync(l => l.LocationId == cmd.StorageLocationId, ct)
            || await _pickLines.ExistsAsync(l => l.LocationId == cmd.StorageLocationId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Storage location cannot be deleted: putaway or pick lines still reference it."));
        }

        if (await _locations.ExistsAsync(
                l => l.ParentLocationId == cmd.StorageLocationId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Storage location cannot be deleted: child bins still sit under it. Reparent them first."));
        }

        _locations.Remove(location);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

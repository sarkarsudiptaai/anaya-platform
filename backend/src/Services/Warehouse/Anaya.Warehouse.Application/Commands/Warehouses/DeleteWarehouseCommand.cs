using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Warehouses;

/// <summary>
/// Deletes a warehouse. Guarded: a warehouse still referenced by any storage
/// location, putaway or pick returns 409 — delete the children (or move the
/// work) first. A warehouse with history is deleted, not deactivated: there
/// is no status column in the DDL, and the guard is what keeps the history
/// reachable.
/// </summary>
public sealed record DeleteWarehouseCommand(Guid WarehouseId) : ICommand;

public sealed class DeleteWarehouseCommandValidator : AbstractValidator<DeleteWarehouseCommand>
{
    public DeleteWarehouseCommandValidator()
    {
        RuleFor(x => x.WarehouseId).NotEmpty();
    }
}

public sealed class DeleteWarehouseCommandHandler : IRequestHandler<DeleteWarehouseCommand, Result>
{
    private readonly IWarehouseRepository _warehouses;
    private readonly IStorageLocationRepository _locations;
    private readonly IPutawayRepository _putaways;
    private readonly IPickRepository _picks;
    private readonly IUnitOfWork _uow;

    public DeleteWarehouseCommandHandler(IWarehouseRepository warehouses,
        IStorageLocationRepository locations, IPutawayRepository putaways, IPickRepository picks,
        IUnitOfWork uow)
    {
        _warehouses = warehouses;
        _locations = locations;
        _putaways = putaways;
        _picks = picks;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteWarehouseCommand cmd, CancellationToken ct)
    {
        var warehouse = await _warehouses.GetByIdAsync(cmd.WarehouseId, ct);
        if (warehouse is null)
        {
            return Result.Failure(Errors.NotFound("Warehouse"));
        }

        if (await _locations.ExistsAsync(l => l.WarehouseId == cmd.WarehouseId, ct)
            || await _putaways.ExistsAsync(p => p.WarehouseId == cmd.WarehouseId, ct)
            || await _picks.ExistsAsync(p => p.WarehouseId == cmd.WarehouseId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Warehouse cannot be deleted: storage locations, putaways or picks still reference it."));
        }

        _warehouses.Remove(warehouse);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

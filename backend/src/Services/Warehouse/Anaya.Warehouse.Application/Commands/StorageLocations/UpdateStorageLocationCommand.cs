using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StorageLocations;

/// <summary>
/// Updates a storage location's zone and capacity. Code and warehouse are
/// the immutable identity and never change. No outbox event.
/// </summary>
public sealed record UpdateStorageLocationCommand(Guid StorageLocationId,
    UpdateStorageLocationRequest Request) : ICommand<StorageLocationResponse>;

public sealed class UpdateStorageLocationCommandValidator
    : AbstractValidator<UpdateStorageLocationCommand>
{
    public UpdateStorageLocationCommandValidator()
    {
        RuleFor(x => x.StorageLocationId).NotEmpty();
        RuleFor(x => x.Request.Capacity).GreaterThan(0)
            .When(x => x.Request.Capacity.HasValue);
    }
}

public sealed class UpdateStorageLocationCommandHandler
    : IRequestHandler<UpdateStorageLocationCommand, Result<StorageLocationResponse>>
{
    private readonly IStorageLocationRepository _locations;
    private readonly IUnitOfWork _uow;

    public UpdateStorageLocationCommandHandler(IStorageLocationRepository locations,
        IUnitOfWork uow)
    {
        _locations = locations;
        _uow = uow;
    }

    public async Task<Result<StorageLocationResponse>> Handle(UpdateStorageLocationCommand cmd,
        CancellationToken ct)
    {
        var location = await _locations.GetByIdAsync(cmd.StorageLocationId, ct);
        if (location is null)
        {
            return Result<StorageLocationResponse>.Failure(Errors.NotFound("StorageLocation"));
        }

        var updated = location.Update(cmd.Request.Zone, cmd.Request.Capacity);
        if (updated.IsFailure)
        {
            return Result<StorageLocationResponse>.Failure(updated.Error!);
        }

        // Slice C bin hierarchy: same-warehouse parent, no cycles.
        if (cmd.Request.ParentLocationId is { } parentId)
        {
            var cursor = await _locations.GetByIdAsync(parentId, ct);
            if (cursor is null || cursor.WarehouseId != location.WarehouseId)
                return Result<StorageLocationResponse>.Failure(Errors.Validation(
                    "Parent location must exist in the same warehouse."));
            for (var depth = 0; cursor is not null && depth < 32; depth++)
            {
                if (cursor.Id == location.Id)
                    return Result<StorageLocationResponse>.Failure(Errors.Validation(
                        "Parent would create a cycle in the bin hierarchy."));
                cursor = cursor.ParentLocationId is { } next
                    ? await _locations.GetByIdAsync(next, ct) : null;
            }
        }
        var reparented = location.SetParent(cmd.Request.ParentLocationId,
            cmd.Request.Kind ?? location.Kind);
        if (reparented.IsFailure)
            return Result<StorageLocationResponse>.Failure(reparented.Error!);

        await _uow.SaveChangesAsync(ct);
        return Result<StorageLocationResponse>.Success(StorageLocationResponse.From(location));
    }
}

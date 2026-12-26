using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Warehouse.Application.Commands.StorageLocations;

/// <summary>
/// Creates a storage location inside a warehouse. Code is unique per
/// (tenant, warehouse) — a duplicate returns 409. The warehouse must exist;
/// a location cannot be created for a warehouse that is not there. No outbox
/// event: a location is internal warehouse layout, not a business event.
/// </summary>
public sealed record CreateStorageLocationCommand(CreateStorageLocationRequest Request)
    : ICommand<StorageLocationResponse>;

public sealed class CreateStorageLocationCommandValidator
    : AbstractValidator<CreateStorageLocationCommand>
{
    public CreateStorageLocationCommandValidator()
    {
        RuleFor(x => x.Request.WarehouseId).NotEmpty();
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Capacity).GreaterThan(0)
            .When(x => x.Request.Capacity.HasValue);
    }
}

public sealed class CreateStorageLocationCommandHandler
    : IRequestHandler<CreateStorageLocationCommand, Result<StorageLocationResponse>>
{
    private readonly IStorageLocationRepository _locations;
    private readonly IWarehouseRepository _warehouses;
    private readonly IUnitOfWork _uow;

    public CreateStorageLocationCommandHandler(IStorageLocationRepository locations,
        IWarehouseRepository warehouses, IUnitOfWork uow)
    {
        _locations = locations;
        _warehouses = warehouses;
        _uow = uow;
    }

    public async Task<Result<StorageLocationResponse>> Handle(CreateStorageLocationCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _warehouses.GetByIdAsync(request.WarehouseId, ct) is null)
        {
            return Result<StorageLocationResponse>.Failure(Errors.NotFound("Warehouse"));
        }

        if (await _locations.ExistsAsync(l => l.WarehouseId == request.WarehouseId
            && l.Code == request.Code, ct))
        {
            return Result<StorageLocationResponse>.Failure(Errors.Conflict(
                $"Storage location {request.Code} already exists in this warehouse."));
        }

        if (request.ParentLocationId is { } parentId)
        {
            var parent = await _locations.GetByIdAsync(parentId, ct);
            if (parent is null || parent.WarehouseId != request.WarehouseId)
                return Result<StorageLocationResponse>.Failure(Errors.Validation(
                    "Parent location must exist in the same warehouse."));
        }

        var created = Domain.StorageLocation.Create(request.WarehouseId, request.Code,
            request.Zone, request.Capacity,
            request.ParentLocationId, request.Kind);
        if (created.IsFailure)
        {
            return Result<StorageLocationResponse>.Failure(created.Error!);
        }

        var location = created.Value!;
        _locations.Add(location);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<StorageLocationResponse>.Failure(Errors.Conflict(
                $"Storage location {request.Code} already exists in this warehouse."));
        }

        return Result<StorageLocationResponse>.Success(StorageLocationResponse.From(location));
    }
}

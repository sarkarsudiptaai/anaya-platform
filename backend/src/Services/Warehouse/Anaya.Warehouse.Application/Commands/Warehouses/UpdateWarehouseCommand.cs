using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Warehouses;

/// <summary>
/// Updates a warehouse's descriptive fields. Code is the immutable business
/// key and never changes. No outbox event: a rename is not a business event
/// for other services.
/// </summary>
public sealed record UpdateWarehouseCommand(Guid WarehouseId, UpdateWarehouseRequest Request)
    : ICommand<WarehouseResponse>;

public sealed class UpdateWarehouseCommandValidator : AbstractValidator<UpdateWarehouseCommand>
{
    public UpdateWarehouseCommandValidator()
    {
        RuleFor(x => x.WarehouseId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.StoreId).NotEmpty().When(x => x.Request.StoreId.HasValue);
    }
}

public sealed class UpdateWarehouseCommandHandler
    : IRequestHandler<UpdateWarehouseCommand, Result<WarehouseResponse>>
{
    private readonly IWarehouseRepository _warehouses;
    private readonly IUnitOfWork _uow;

    public UpdateWarehouseCommandHandler(IWarehouseRepository warehouses, IUnitOfWork uow)
    {
        _warehouses = warehouses;
        _uow = uow;
    }

    public async Task<Result<WarehouseResponse>> Handle(UpdateWarehouseCommand cmd,
        CancellationToken ct)
    {
        var warehouse = await _warehouses.GetByIdAsync(cmd.WarehouseId, ct);
        if (warehouse is null)
        {
            return Result<WarehouseResponse>.Failure(Errors.NotFound("Warehouse"));
        }

        var updated = warehouse.Update(cmd.Request.Name, cmd.Request.StoreId, cmd.Request.Address);
        if (updated.IsFailure)
        {
            return Result<WarehouseResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WarehouseResponse>.Success(WarehouseResponse.From(warehouse));
    }
}

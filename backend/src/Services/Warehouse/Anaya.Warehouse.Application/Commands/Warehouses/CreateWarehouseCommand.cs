using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Warehouse.Application.Commands.Warehouses;

/// <summary>
/// Creates a warehouse. Code is unique per tenant — a duplicate returns 409.
/// Emits <c>WarehouseCreated</c>: masters are meaningful downstream (a new
/// warehouse is a new place stock can sit), unlike DRAFT documents.
/// </summary>
public sealed record CreateWarehouseCommand(CreateWarehouseRequest Request)
    : ICommand<WarehouseResponse>;

public sealed class CreateWarehouseCommandValidator : AbstractValidator<CreateWarehouseCommand>
{
    public CreateWarehouseCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.StoreId).NotEmpty().When(x => x.Request.StoreId.HasValue);
    }
}

public sealed class CreateWarehouseCommandHandler
    : IRequestHandler<CreateWarehouseCommand, Result<WarehouseResponse>>
{
    private readonly IWarehouseRepository _warehouses;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateWarehouseCommandHandler(IWarehouseRepository warehouses, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _warehouses = warehouses;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<WarehouseResponse>> Handle(CreateWarehouseCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _warehouses.ExistsAsync(w => w.Code == request.Code, ct))
        {
            return Result<WarehouseResponse>.Failure(Errors.Conflict(
                $"Warehouse {request.Code} already exists."));
        }

        var created = Domain.Warehouse.Create(request.Code, request.Name, request.StoreId,
            request.Address);
        if (created.IsFailure)
        {
            return Result<WarehouseResponse>.Failure(created.Error!);
        }

        var warehouse = created.Value!;
        _warehouses.Add(warehouse);

        await _outbox.AddAsync("Warehouse", warehouse.Id, nameof(WarehouseCreated),
            new WarehouseCreated(_tenant.TenantId, warehouse.Id, warehouse.Code,
                warehouse.Name, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<WarehouseResponse>.Failure(Errors.Conflict(
                $"Warehouse {request.Code} already exists."));
        }

        return Result<WarehouseResponse>.Success(WarehouseResponse.From(warehouse));
    }
}

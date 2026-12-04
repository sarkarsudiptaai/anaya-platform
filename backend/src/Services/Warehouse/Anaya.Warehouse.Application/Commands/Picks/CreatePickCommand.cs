using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Creates a pick for a sales order. The order is the Orders service's
/// document — the caller supplies its id; this service does not validate it
/// against Orders (cross-service ids are not validated in handlers, per the
/// platform rule). The warehouse must exist. No outbox event: a DRAFT pick
/// is internal work until it completes.
/// </summary>
public sealed record CreatePickCommand(CreatePickRequest Request) : ICommand<PickResponse>;

public sealed class CreatePickCommandValidator : AbstractValidator<CreatePickCommand>
{
    public CreatePickCommandValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.WarehouseId).NotEmpty();
        RuleFor(x => x.Request.Picker).NotEmpty().When(x => x.Request.Picker.HasValue);
    }
}

public sealed class CreatePickCommandHandler
    : IRequestHandler<CreatePickCommand, Result<PickResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IWarehouseRepository _warehouses;
    private readonly IUnitOfWork _uow;

    public CreatePickCommandHandler(IPickRepository picks, IWarehouseRepository warehouses,
        IUnitOfWork uow)
    {
        _picks = picks;
        _warehouses = warehouses;
        _uow = uow;
    }

    public async Task<Result<PickResponse>> Handle(CreatePickCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _warehouses.GetByIdAsync(request.WarehouseId, ct) is null)
        {
            return Result<PickResponse>.Failure(Errors.NotFound("Warehouse"));
        }

        var created = Domain.Pick.Create(request.OrderId, request.WarehouseId, request.Picker);
        if (created.IsFailure)
        {
            return Result<PickResponse>.Failure(created.Error!);
        }

        var pick = created.Value!;
        _picks.Add(pick);
        await _uow.SaveChangesAsync(ct);
        return Result<PickResponse>.Success(PickResponse.From(pick));
    }
}

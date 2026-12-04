using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Putaways;

/// <summary>
/// Creates a putaway for a posted GRN. The GRN is Procurement's document —
/// the caller supplies its id; this service does not validate it against
/// Procurement (cross-service ids are not validated in handlers, per the
/// platform rule). The warehouse must exist. No outbox event: a DRAFT
/// putaway is internal work until it completes.
/// </summary>
public sealed record CreatePutawayCommand(CreatePutawayRequest Request)
    : ICommand<PutawayResponse>;

public sealed class CreatePutawayCommandValidator : AbstractValidator<CreatePutawayCommand>
{
    public CreatePutawayCommandValidator()
    {
        RuleFor(x => x.Request.GrnId).NotEmpty();
        RuleFor(x => x.Request.WarehouseId).NotEmpty();
    }
}

public sealed class CreatePutawayCommandHandler
    : IRequestHandler<CreatePutawayCommand, Result<PutawayResponse>>
{
    private readonly IPutawayRepository _putaways;
    private readonly IWarehouseRepository _warehouses;
    private readonly IUnitOfWork _uow;

    public CreatePutawayCommandHandler(IPutawayRepository putaways,
        IWarehouseRepository warehouses, IUnitOfWork uow)
    {
        _putaways = putaways;
        _warehouses = warehouses;
        _uow = uow;
    }

    public async Task<Result<PutawayResponse>> Handle(CreatePutawayCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _warehouses.GetByIdAsync(request.WarehouseId, ct) is null)
        {
            return Result<PutawayResponse>.Failure(Errors.NotFound("Warehouse"));
        }

        var created = Domain.Putaway.Create(request.GrnId, request.WarehouseId,
            request.PutawayDate);
        if (created.IsFailure)
        {
            return Result<PutawayResponse>.Failure(created.Error!);
        }

        var putaway = created.Value!;
        _putaways.Add(putaway);
        await _uow.SaveChangesAsync(ct);
        return Result<PutawayResponse>.Success(PutawayResponse.From(putaway));
    }
}

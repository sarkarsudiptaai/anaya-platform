using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Putaways;

/// <summary>
/// Completes an IN_PROGRESS putaway: every line is now in its storage
/// location. Requires at least one line — a putaway with nothing put away
/// cannot complete. Emits <c>WarehousePutawayCompleted</c> with the GRN id,
/// so downstream services (reporting, replenishment) can follow the receipt
/// into its locations.
/// </summary>
public sealed record CompletePutawayCommand(Guid PutawayId) : ICommand<PutawayResponse>;

public sealed class CompletePutawayCommandValidator : AbstractValidator<CompletePutawayCommand>
{
    public CompletePutawayCommandValidator()
    {
        RuleFor(x => x.PutawayId).NotEmpty();
    }
}

public sealed class CompletePutawayCommandHandler
    : IRequestHandler<CompletePutawayCommand, Result<PutawayResponse>>
{
    private readonly IPutawayRepository _putaways;
    private readonly IPutawayLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompletePutawayCommandHandler(IPutawayRepository putaways,
        IPutawayLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _putaways = putaways;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PutawayResponse>> Handle(CompletePutawayCommand cmd,
        CancellationToken ct)
    {
        var putaway = await _putaways.GetByIdAsync(cmd.PutawayId, ct);
        if (putaway is null)
        {
            return Result<PutawayResponse>.Failure(Errors.NotFound("Putaway"));
        }

        if (!await _lines.ExistsAsync(l => l.PutawayId == cmd.PutawayId, ct))
        {
            return Result<PutawayResponse>.Failure(Errors.Validation(
                "A putaway with no lines cannot be completed."));
        }

        var completed = putaway.Complete();
        if (completed.IsFailure)
        {
            return Result<PutawayResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("Putaway", putaway.Id, nameof(WarehousePutawayCompleted),
            new WarehousePutawayCompleted(_tenant.TenantId, putaway.Id, putaway.GrnId,
                putaway.WarehouseId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PutawayResponse>.Success(PutawayResponse.From(putaway));
    }
}

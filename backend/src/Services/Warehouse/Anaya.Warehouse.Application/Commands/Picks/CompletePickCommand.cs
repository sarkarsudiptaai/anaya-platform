using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Completes an IN_PROGRESS pick: the ordered goods are collected and ready
/// for dispatch. Requires at least one line — a pick with nothing picked
/// cannot complete. Emits <c>WarehousePickCompleted</c> with the order id,
/// so the Orders service can move the order to dispatch. Picking moves no
/// stock by itself — Inventory owns quantities.
/// </summary>
public sealed record CompletePickCommand(Guid PickId) : ICommand<PickResponse>;

public sealed class CompletePickCommandValidator : AbstractValidator<CompletePickCommand>
{
    public CompletePickCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
    }
}

public sealed class CompletePickCommandHandler
    : IRequestHandler<CompletePickCommand, Result<PickResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompletePickCommandHandler(IPickRepository picks, IPickLineRepository lines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _picks = picks;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PickResponse>> Handle(CompletePickCommand cmd, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
        {
            return Result<PickResponse>.Failure(Errors.NotFound("Pick"));
        }

        if (!await _lines.ExistsAsync(l => l.PickId == cmd.PickId, ct))
        {
            return Result<PickResponse>.Failure(Errors.Validation(
                "A pick with no lines cannot be completed."));
        }

        var completed = pick.Complete();
        if (completed.IsFailure)
        {
            return Result<PickResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("Pick", pick.Id, nameof(WarehousePickCompleted),
            new WarehousePickCompleted(_tenant.TenantId, pick.Id, pick.OrderId,
                pick.WarehouseId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PickResponse>.Success(PickResponse.From(pick));
    }
}

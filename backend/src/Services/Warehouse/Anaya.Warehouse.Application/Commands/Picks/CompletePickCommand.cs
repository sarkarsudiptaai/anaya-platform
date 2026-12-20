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
    private readonly ILocationBalanceRepository? _locationBalances;
    private readonly IShortPickExceptionRepository? _shortPicks;

    public CompletePickCommandHandler(IPickRepository picks, IPickLineRepository lines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        ILocationBalanceRepository? locationBalances = null,
        IShortPickExceptionRepository? shortPicks = null)
    {
        _picks = picks;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _locationBalances = locationBalances;
        _shortPicks = shortPicks;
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

        // S-E8.10: location balances fall; short picks become exceptions
        // (count/reallocate trigger), never silently absorbed. A location
        // with no balance row (pre-Slice-8 stock) deducts nothing but the
        // shortfall against ordered still cases.
        {
            var page = 1;
            while (true)
            {
                var rows = await _lines.ListAsync(l => l.PickId == cmd.PickId,
                    new PaginationParams(page, 100), ct);
                foreach (var line in rows.Items)
                {
                    if (_locationBalances is not null)
                    {
                        var bal = await _locationBalances.GetAsync(
                            pick.WarehouseId, line.LocationId, line.SkuId, ct);
                        if (bal is not null)
                        {
                            var deducted = bal.Deduct(Math.Min(line.QtyPicked, bal.Qty));
                            if (deducted.IsFailure && bal.Qty > 0)
                                return Result<PickResponse>.Failure(deducted.Error!);
                        }
                    }
                    if (line.IsShortPick && _shortPicks is not null)
                    {
                        _shortPicks.Add(Domain.ShortPickException.Create(pick.Id,
                            line.SkuId, line.LocationId, line.QtyOrdered!.Value, line.QtyPicked));
                    }
                }
                if (rows.Items.Count == 0 || page * 100 >= rows.Total) break;
                page++;
            }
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

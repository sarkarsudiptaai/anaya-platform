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
    private readonly ILocationBalanceRepository? _locationBalances;

    public CompletePutawayCommandHandler(IPutawayRepository putaways,
        IPutawayLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant, ILocationBalanceRepository? locationBalances = null)
    {
        _putaways = putaways;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _locationBalances = locationBalances;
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

        // S-E8.10: location balances rise on putaway completion.
        if (_locationBalances is not null)
        {
            var page = 1;
            while (true)
            {
                var rows = await _lines.ListAsync(l => l.PutawayId == cmd.PutawayId,
                    new PaginationParams(page, 100), ct);
                foreach (var line in rows.Items)
                {
                    var bal = await _locationBalances.GetAsync(
                        putaway.WarehouseId, line.LocationId, line.SkuId, ct);
                    if (bal is null)
                    {
                        var createdBal = Domain.LocationBalance.Create(
                            putaway.WarehouseId, line.LocationId, line.SkuId);
                        if (createdBal.IsFailure)
                            return Result<PutawayResponse>.Failure(createdBal.Error!);
                        bal = createdBal.Value!;
                        _locationBalances.Add(bal);
                    }
                    var added = bal.Add(line.Qty);
                    if (added.IsFailure) return Result<PutawayResponse>.Failure(added.Error!);
                }
                if (rows.Items.Count == 0 || page * 100 >= rows.Total) break;
                page++;
            }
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

using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Marks an offline-created sale as synced (sets SyncedAt). The offline
/// sync queue entry going SYNCED is the sync record; this is the sale-level
/// marker the till reads back. Only an offline sale that has not been synced
/// yet can be marked.
/// </summary>
public sealed record MarkSaleSyncedCommand(Guid SaleId) : ICommand<SaleResponse>;

public sealed class MarkSaleSyncedCommandValidator : AbstractValidator<MarkSaleSyncedCommand>
{
    public MarkSaleSyncedCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
    }
}

public sealed class MarkSaleSyncedCommandHandler
    : IRequestHandler<MarkSaleSyncedCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly IUnitOfWork _uow;

    public MarkSaleSyncedCommandHandler(ISaleRepository sales, IUnitOfWork uow)
    {
        _sales = sales;
        _uow = uow;
    }

    public async Task<Result<SaleResponse>> Handle(MarkSaleSyncedCommand cmd,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        }

        var marked = sale.MarkSynced();
        if (marked.IsFailure)
        {
            return Result<SaleResponse>.Failure(marked.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}

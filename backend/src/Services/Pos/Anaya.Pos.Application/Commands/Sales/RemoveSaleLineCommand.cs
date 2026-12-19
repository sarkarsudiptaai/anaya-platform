using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Removes a line from a DRAFT sale and re-derives the sale totals.
/// Slice 6 (S-E2.10): the removed line is retained as line-void evidence
/// (item/qty/value/reason/actor) + audit — deletion never erases it.
/// </summary>
public sealed record RemoveSaleLineCommand(Guid SaleId, Guid SaleLineId,
    PosActor? Actor = null, string? Reason = null) : ICommand;

public sealed class RemoveSaleLineCommandValidator : AbstractValidator<RemoveSaleLineCommand>
{
    public RemoveSaleLineCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.SaleLineId).NotEmpty();
    }
}

public sealed class RemoveSaleLineCommandHandler
    : IRequestHandler<RemoveSaleLineCommand, Result>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly ISaleLineVoidRepository? _lineVoids;
    private readonly IPosAuditLogRepository? _audit;

    public RemoveSaleLineCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        IUnitOfWork uow, ISaleLineVoidRepository? lineVoids = null,
        IPosAuditLogRepository? audit = null)
    {
        _sales = sales;
        _lines = lines;
        _uow = uow;
        _lineVoids = lineVoids;
        _audit = audit;
    }

    public async Task<Result> Handle(RemoveSaleLineCommand cmd, CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Lines can only be removed from a DRAFT sale (current status: {sale.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.SaleLineId, ct);
        if (line is null || line.SaleId != cmd.SaleId)
        {
            return Result.Failure(Errors.NotFound("SaleLine"));
        }

        if (cmd.Actor is { UserId: var actorId } && actorId != Guid.Empty)
        {
            _lineVoids?.Add(Domain.SaleLineVoid.Create(line,
                cmd.Reason ?? "LINE_REMOVED", actorId, null));
            _audit?.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId,
                actorId, null, Domain.PosAuditLog.LineVoided, "Sale", sale.Id,
                cmd.Reason,
                $"sku={line.SkuId} qty={line.Qty} value={line.LineTotal}").Value!);
        }
        _lines.Remove(line);

        var remaining = await ListLinesAsync(cmd.SaleId, ct);
        remaining.RemoveAll(l => l.Id == line.Id);
        var recalculated = sale.Recalculate(remaining);
        if (recalculated.IsFailure)
        {
            return Result.Failure(recalculated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var lines = new List<Domain.SaleLine>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return lines;
    }
}

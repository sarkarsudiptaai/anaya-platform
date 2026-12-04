using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Removes a line from a DRAFT sale and re-derives the sale totals. Lines
/// are never edited — they are removed and re-added.
/// </summary>
public sealed record RemoveSaleLineCommand(Guid SaleId, Guid SaleLineId) : ICommand;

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

    public RemoveSaleLineCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        IUnitOfWork uow)
    {
        _sales = sales;
        _lines = lines;
        _uow = uow;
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

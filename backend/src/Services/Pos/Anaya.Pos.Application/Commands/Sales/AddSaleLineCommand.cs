using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Adds a line to a DRAFT sale and re-derives the sale totals from all its
/// lines. The line's tax and total are computed by the domain (tax on the
/// discounted value at the given rate); the caller supplies the price as
/// charged, which stands even if the master price changes later.
/// </summary>
public sealed record AddSaleLineCommand(Guid SaleId, AddSaleLineRequest Request)
    : ICommand<SaleLineResponse>;

public sealed class AddSaleLineCommandValidator : AbstractValidator<AddSaleLineCommand>
{
    public AddSaleLineCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.UnitPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Discount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.TaxRate).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.BatchId).NotEmpty().When(x => x.Request.BatchId.HasValue);
    }
}

public sealed class AddSaleLineCommandHandler
    : IRequestHandler<AddSaleLineCommand, Result<SaleLineResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IStoreAssortmentRepository? _assortment;
    private readonly IMasterPackRepository? _pack;

    public AddSaleLineCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        IUnitOfWork uow, IStoreAssortmentRepository? assortment = null,
        IMasterPackRepository? pack = null)
    {
        _sales = sales;
        _lines = lines;
        _uow = uow;
        _assortment = assortment;
        _pack = pack;
    }

    public async Task<Result<SaleLineResponse>> Handle(AddSaleLineCommand cmd,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleLineResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result<SaleLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT sale (current status: {sale.Status})."));
        }

        var request = cmd.Request;
        // S-E3.3: blocked/recalled/delisted/unlisted/deactivated SKUs
        // cannot be sold online; the forced pack update does the same
        // offline after sync.
        var sellable = await SellabilityChecker.CheckAsync(
            _assortment, _pack, sale.StoreId, request.SkuId, ct);
        if (sellable.IsFailure)
        {
            return Result<SaleLineResponse>.Failure(sellable.Error!);
        }

        var created = Domain.SaleLine.Create(cmd.SaleId, request.SkuId, request.Qty,
            request.UnitPrice, request.Discount, request.TaxRate, request.BatchId);
        if (created.IsFailure)
        {
            return Result<SaleLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);

        var allLines = await ListLinesAsync(cmd.SaleId, ct);
        allLines.Add(line);
        var recalculated = sale.Recalculate(allLines);
        if (recalculated.IsFailure)
        {
            return Result<SaleLineResponse>.Failure(recalculated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SaleLineResponse>.Success(SaleLineResponse.From(line));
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

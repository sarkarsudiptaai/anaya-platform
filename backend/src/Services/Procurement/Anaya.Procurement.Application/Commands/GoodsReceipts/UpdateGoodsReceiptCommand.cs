using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>
/// Updates a DRAFT receipt: received date and the whole line set (old lines
/// are removed, new ones added). GRN number, purchase order and store never
/// change after creation. No outbox event.
/// </summary>
public sealed record UpdateGoodsReceiptCommand(Guid GoodsReceiptId, CreateGoodsReceiptRequest Request) : ICommand<GoodsReceiptResponse>;

public sealed class UpdateGoodsReceiptCommandValidator : AbstractValidator<UpdateGoodsReceiptCommand>
{
    public UpdateGoodsReceiptCommandValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
        RuleFor(x => x.Request.ReceivedDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.Lines).NotEmpty();
        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.PoLineId).NotEmpty();
            line.RuleFor(l => l.SkuId).NotEmpty();
            line.RuleFor(l => l.QtyReceived).GreaterThan(0);
            line.RuleFor(l => l.QtyAccepted).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.QtyAccepted).LessThanOrEqualTo(l => l.QtyReceived)
                .WithMessage("QtyAccepted cannot exceed QtyReceived.");
        });
    }
}

public sealed class UpdateGoodsReceiptCommandHandler : IRequestHandler<UpdateGoodsReceiptCommand, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IPurchaseOrderLineRepository _poLines;
    private readonly IUnitOfWork _uow;

    public UpdateGoodsReceiptCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IPurchaseOrderLineRepository poLines, IUnitOfWork uow)
    {
        _receipts = receipts;
        _lines = lines;
        _poLines = poLines;
        _uow = uow;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(UpdateGoodsReceiptCommand cmd, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(cmd.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.NotFound($"Goods receipt {cmd.GoodsReceiptId} was not found."));
        }

        if (receipt.Status != Domain.GoodsReceipt.Draft)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                $"Only a DRAFT goods receipt can be updated (current status: {receipt.Status})."));
        }

        var newLines = new List<Domain.GoodsReceiptLine>();
        foreach (var item in cmd.Request.Lines)
        {
            var poLine = await _poLines.GetByIdAsync(item.PoLineId, ct);
            if (poLine is null)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation("Purchase order line does not exist."));
            }

            if (poLine.PoId != receipt.PoId)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                    "Purchase order line does not belong to this purchase order."));
            }

            if (poLine.SkuId != item.SkuId)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                    "SKU does not match the purchase order line."));
            }

            var line = Domain.GoodsReceiptLine.Create(receipt.Id, item.PoLineId, item.SkuId,
                item.QtyReceived, item.QtyAccepted, item.BatchId);
            if (line.IsFailure)
            {
                return Result<GoodsReceiptResponse>.Failure(line.Error!);
            }

            newLines.Add(line.Value!);
        }

        var existingLines = await _lines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        foreach (var old in existingLines.Items)
        {
            _lines.Remove(old);
        }

        foreach (var line in newLines)
        {
            _lines.Add(line);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, newLines));
    }
}

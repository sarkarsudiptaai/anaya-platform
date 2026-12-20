using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>
/// Creates a goods receipt (DRAFT) with its lines against a purchase order.
/// No outbox event — stock moves only when the receipt is posted. A repeated
/// create with the same idempotency key returns the original receipt.
/// </summary>
public sealed record CreateGoodsReceiptCommand(CreateGoodsReceiptRequest Request) : ICommand<GoodsReceiptResponse>;

public sealed class CreateGoodsReceiptCommandValidator : AbstractValidator<CreateGoodsReceiptCommand>
{
    public CreateGoodsReceiptCommandValidator()
    {
        RuleFor(x => x.Request.GrnNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.PoId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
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

public sealed class CreateGoodsReceiptCommandHandler : IRequestHandler<CreateGoodsReceiptCommand, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IPurchaseOrderLineRepository _poLines;
    private readonly IUnitOfWork _uow;

    public CreateGoodsReceiptCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IPurchaseOrderRepository orders,
        IPurchaseOrderLineRepository poLines, IUnitOfWork uow)
    {
        _receipts = receipts;
        _lines = lines;
        _orders = orders;
        _poLines = poLines;
        _uow = uow;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(CreateGoodsReceiptCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        // Idempotent replay: the same key returns the original receipt.
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _receipts.ListAsync(g => g.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            if (existing.Items.Count > 0)
            {
                var existingReceipt = existing.Items[0];
                var receiptLines = await _lines.ListAsync(l => l.GrnId == existingReceipt.Id,
                    new PaginationParams(1, 500), ct);
                return Result<GoodsReceiptResponse>.SuccessReplay(
                    GoodsReceiptResponse.From(existingReceipt, receiptLines.Items));
            }
        }

        var order = await _orders.GetByIdAsync(request.PoId, ct);
        if (order is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation("Purchase order does not exist."));
        }

        if (order.Status is not (Domain.PurchaseOrder.Sent
            or Domain.PurchaseOrder.PartiallyReceived or Domain.PurchaseOrder.Received))
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                $"Goods cannot be received against a purchase order in status {order.Status}."));
        }

        if (await _receipts.ExistsAsync(g => g.GrnNumber == request.GrnNumber, ct))
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Conflict($"GRN number '{request.GrnNumber}' already exists."));
        }

        var created = Domain.GoodsReceipt.Create(request.GrnNumber, request.PoId,
            request.StoreId, request.ReceivedDate, request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<GoodsReceiptResponse>.Failure(created.Error!);
        }

        var receipt = created.Value!;
        var lines = new List<Domain.GoodsReceiptLine>();
        foreach (var item in request.Lines)
        {
            var poLine = await _poLines.GetByIdAsync(item.PoLineId, ct);
            if (poLine is null)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation("Purchase order line does not exist."));
            }

            if (poLine.PoId != request.PoId)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                    "Purchase order line does not belong to this purchase order."));
            }

            if (poLine.SkuId != item.SkuId)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Validation(
                    "SKU does not match the purchase order line."));
            }

            // Over-receipt scan guard (Slice 7, S-E6.3): cumulative
            // accepted may not exceed ordered — caught at scan/create
            // time with live variance, not only at post.
            var alreadyInDraft = lines
                .Where(l => l.PoLineId == item.PoLineId)
                .Sum(l => l.QtyAccepted);
            if (poLine.QtyReceived + alreadyInDraft + item.QtyAccepted
                    > poLine.QtyOrdered)
            {
                return Result<GoodsReceiptResponse>.Failure(Errors.Conflict(
                    $"Over-receipt guard: ordered {poLine.QtyOrdered}, " +
                    $"already received {poLine.QtyReceived}, this receipt " +
                    $"accepts {alreadyInDraft + item.QtyAccepted}."));
            }

            var line = Domain.GoodsReceiptLine.Create(receipt.Id, item.PoLineId, item.SkuId,
                item.QtyReceived, item.QtyAccepted, item.BatchId);
            if (line.IsFailure)
            {
                return Result<GoodsReceiptResponse>.Failure(line.Error!);
            }

            lines.Add(line.Value!);
        }

        _receipts.Add(receipt);
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.Conflict($"GRN number '{request.GrnNumber}' already exists."));
        }

        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, lines));
    }
}

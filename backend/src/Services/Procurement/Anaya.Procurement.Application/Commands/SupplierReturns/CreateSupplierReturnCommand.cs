using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>
/// Creates a return of goods to the supplier against a posted goods receipt
/// (DRAFT). The store is copied from the GRN (integration pass §8 L11) so
/// completion can name the store the goods leave. The quantity is capped
/// cumulatively: already-committed (APPROVED/COMPLETED) returns against the
/// GRN/SKU plus this quantity must not exceed what the receipt accepted —
/// see <see cref="SupplierReturnCap"/>. No outbox event — stock moves only
/// when the return is completed.
/// </summary>
public sealed record CreateSupplierReturnCommand(CreateSupplierReturnRequest Request) : ICommand<SupplierReturnResponse>;

public sealed class CreateSupplierReturnCommandValidator : AbstractValidator<CreateSupplierReturnCommand>
{
    public CreateSupplierReturnCommandValidator()
    {
        RuleFor(x => x.Request.GrnId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.ReasonCode).NotEmpty().MaximumLength(64);
    }
}

public sealed class CreateSupplierReturnCommandHandler : IRequestHandler<CreateSupplierReturnCommand, Result<SupplierReturnResponse>>
{
    private readonly ISupplierReturnRepository _returns;
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _receiptLines;
    private readonly IUnitOfWork _uow;

    public CreateSupplierReturnCommandHandler(ISupplierReturnRepository returns,
        IGoodsReceiptRepository receipts, IGoodsReceiptLineRepository receiptLines, IUnitOfWork uow)
    {
        _returns = returns;
        _receipts = receipts;
        _receiptLines = receiptLines;
        _uow = uow;
    }

    public async Task<Result<SupplierReturnResponse>> Handle(CreateSupplierReturnCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var receipt = await _receipts.GetByIdAsync(request.GrnId, ct);
        if (receipt is null)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation("Goods receipt does not exist."));
        }

        if (receipt.Status != Domain.GoodsReceipt.Posted)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation(
                $"Goods can only be returned against a POSTED goods receipt (current status: {receipt.Status})."));
        }

        var accepted = await SupplierReturnCap.AcceptedQtyAsync(_receiptLines,
            request.GrnId, request.SkuId, ct);
        var skuOnReceipt = await _receiptLines.ExistsAsync(
            l => l.GrnId == request.GrnId && l.SkuId == request.SkuId, ct);
        if (!skuOnReceipt)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation(
                "This SKU was not received on the goods receipt."));
        }

        var committed = await SupplierReturnCap.CommittedQtyAsync(_returns,
            request.GrnId, request.SkuId, excludeReturnId: null, ct);
        var cap = SupplierReturnCap.Check(accepted, committed, request.Qty);
        if (cap.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(cap.Error!);
        }

        var created = Domain.SupplierReturn.Create(request.GrnId, receipt.StoreId,
            request.SkuId, request.Qty, request.ReasonCode);
        if (created.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(created.Error!);
        }

        var supplierReturn = created.Value!;
        _returns.Add(supplierReturn);
        await _uow.SaveChangesAsync(ct);
        return Result<SupplierReturnResponse>.Success(SupplierReturnResponse.From(supplierReturn));
    }
}

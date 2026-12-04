using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>
/// Creates a return of goods to the supplier against a posted goods receipt
/// (DRAFT). The quantity cannot exceed what the receipt accepted for that SKU.
/// No outbox event — stock moves only when the return is completed.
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

        var lines = await _receiptLines.ListAsync(l => l.GrnId == request.GrnId
            && l.SkuId == request.SkuId, new PaginationParams(1, 500), ct);
        var accepted = lines.Items.Sum(l => l.QtyAccepted);
        if (lines.Items.Count == 0)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation(
                "This SKU was not received on the goods receipt."));
        }

        if (request.Qty > accepted)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation(
                $"Cannot return {request.Qty}: the receipt accepted {accepted} of this SKU."));
        }

        var created = Domain.SupplierReturn.Create(request.GrnId, request.SkuId,
            request.Qty, request.ReasonCode);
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

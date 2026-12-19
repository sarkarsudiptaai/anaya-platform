using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>
/// Approves a DRAFT return — the transition that commits its quantity
/// against the GRN, so the cumulative cap is re-checked here (integration
/// pass §8 L11): DRAFTs do not count against the cap at create, therefore
/// two full-quantity drafts can exist but only the first approval passes.
/// See <see cref="SupplierReturnCap"/>. No outbox event — stock moves only
/// on completion.
/// </summary>
public sealed record ApproveSupplierReturnCommand(Guid SupplierReturnId) : ICommand<SupplierReturnResponse>;

public sealed class ApproveSupplierReturnCommandValidator : AbstractValidator<ApproveSupplierReturnCommand>
{
    public ApproveSupplierReturnCommandValidator()
    {
        RuleFor(x => x.SupplierReturnId).NotEmpty();
    }
}

public sealed class ApproveSupplierReturnCommandHandler : IRequestHandler<ApproveSupplierReturnCommand, Result<SupplierReturnResponse>>
{
    private readonly ISupplierReturnRepository _returns;
    private readonly IGoodsReceiptLineRepository _receiptLines;
    private readonly IUnitOfWork _uow;

    public ApproveSupplierReturnCommandHandler(ISupplierReturnRepository returns,
        IGoodsReceiptLineRepository receiptLines, IUnitOfWork uow)
    {
        _returns = returns;
        _receiptLines = receiptLines;
        _uow = uow;
    }

    public async Task<Result<SupplierReturnResponse>> Handle(ApproveSupplierReturnCommand cmd, CancellationToken ct)
    {
        var supplierReturn = await _returns.GetByIdAsync(cmd.SupplierReturnId, ct);
        if (supplierReturn is null)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.NotFound($"Supplier return {cmd.SupplierReturnId} was not found."));
        }

        if (supplierReturn.Status != Domain.SupplierReturn.Draft)
        {
            // Let the aggregate produce the wrong-state error, unmutated.
            var wrongState = supplierReturn.Approve();
            return Result<SupplierReturnResponse>.Failure(wrongState.Error!);
        }

        var accepted = await SupplierReturnCap.AcceptedQtyAsync(_receiptLines,
            supplierReturn.GrnId, supplierReturn.SkuId, ct);
        var committed = await SupplierReturnCap.CommittedQtyAsync(_returns,
            supplierReturn.GrnId, supplierReturn.SkuId, supplierReturn.Id, ct);
        var cap = SupplierReturnCap.Check(accepted, committed, supplierReturn.Qty);
        if (cap.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(cap.Error!);
        }

        var approved = supplierReturn.Approve();
        if (approved.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(approved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SupplierReturnResponse>.Success(SupplierReturnResponse.From(supplierReturn));
    }
}

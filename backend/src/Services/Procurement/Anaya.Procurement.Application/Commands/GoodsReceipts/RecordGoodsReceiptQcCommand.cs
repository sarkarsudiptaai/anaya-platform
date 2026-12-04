using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>
/// Records the QC outcome for one receipt line. A failed line accepts nothing:
/// its whole received quantity becomes rejected. No outbox event.
/// </summary>
public sealed record RecordGoodsReceiptQcCommand(Guid GoodsReceiptId, Guid GoodsReceiptLineId, bool Passed) : ICommand<GoodsReceiptLineResponse>;

public sealed class RecordGoodsReceiptQcCommandValidator : AbstractValidator<RecordGoodsReceiptQcCommand>
{
    public RecordGoodsReceiptQcCommandValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
        RuleFor(x => x.GoodsReceiptLineId).NotEmpty();
    }
}

public sealed class RecordGoodsReceiptQcCommandHandler : IRequestHandler<RecordGoodsReceiptQcCommand, Result<GoodsReceiptLineResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RecordGoodsReceiptQcCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IUnitOfWork uow)
    {
        _receipts = receipts;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<GoodsReceiptLineResponse>> Handle(RecordGoodsReceiptQcCommand cmd, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(cmd.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptLineResponse>.Failure(Errors.NotFound($"Goods receipt {cmd.GoodsReceiptId} was not found."));
        }

        if (receipt.Status != Domain.GoodsReceipt.QcPending)
        {
            return Result<GoodsReceiptLineResponse>.Failure(Errors.Validation(
                $"QC can only be recorded while the receipt is QC_PENDING (current status: {receipt.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.GoodsReceiptLineId, ct);
        if (line is null || line.GrnId != cmd.GoodsReceiptId)
        {
            return Result<GoodsReceiptLineResponse>.Failure(Errors.NotFound($"Goods receipt line {cmd.GoodsReceiptLineId} was not found."));
        }

        var decided = line.ApplyQc(cmd.Passed);
        if (decided.IsFailure)
        {
            return Result<GoodsReceiptLineResponse>.Failure(decided.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GoodsReceiptLineResponse>.Success(GoodsReceiptLineResponse.From(line));
    }
}

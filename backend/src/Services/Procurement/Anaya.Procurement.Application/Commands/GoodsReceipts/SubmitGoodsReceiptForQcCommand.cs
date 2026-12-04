using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>Moves a DRAFT receipt to QC_PENDING so its lines can be inspected. No outbox event.</summary>
public sealed record SubmitGoodsReceiptForQcCommand(Guid GoodsReceiptId) : ICommand<GoodsReceiptResponse>;

public sealed class SubmitGoodsReceiptForQcCommandValidator : AbstractValidator<SubmitGoodsReceiptForQcCommand>
{
    public SubmitGoodsReceiptForQcCommandValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
    }
}

public sealed class SubmitGoodsReceiptForQcCommandHandler : IRequestHandler<SubmitGoodsReceiptForQcCommand, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public SubmitGoodsReceiptForQcCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IUnitOfWork uow)
    {
        _receipts = receipts;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(SubmitGoodsReceiptForQcCommand cmd, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(cmd.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.NotFound($"Goods receipt {cmd.GoodsReceiptId} was not found."));
        }

        var submitted = receipt.SubmitForQc();
        if (submitted.IsFailure)
        {
            return Result<GoodsReceiptResponse>.Failure(submitted.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, lines.Items));
    }
}

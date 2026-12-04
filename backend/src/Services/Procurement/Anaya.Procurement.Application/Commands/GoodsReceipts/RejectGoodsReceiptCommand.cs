using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.GoodsReceipts;

/// <summary>Rejects a DRAFT or QC_PENDING receipt. No stock moves, no outbox event.</summary>
public sealed record RejectGoodsReceiptCommand(Guid GoodsReceiptId) : ICommand<GoodsReceiptResponse>;

public sealed class RejectGoodsReceiptCommandValidator : AbstractValidator<RejectGoodsReceiptCommand>
{
    public RejectGoodsReceiptCommandValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
    }
}

public sealed class RejectGoodsReceiptCommandHandler : IRequestHandler<RejectGoodsReceiptCommand, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RejectGoodsReceiptCommandHandler(IGoodsReceiptRepository receipts,
        IGoodsReceiptLineRepository lines, IUnitOfWork uow)
    {
        _receipts = receipts;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(RejectGoodsReceiptCommand cmd, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(cmd.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.NotFound($"Goods receipt {cmd.GoodsReceiptId} was not found."));
        }

        var rejected = receipt.Reject();
        if (rejected.IsFailure)
        {
            return Result<GoodsReceiptResponse>.Failure(rejected.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, lines.Items));
    }
}

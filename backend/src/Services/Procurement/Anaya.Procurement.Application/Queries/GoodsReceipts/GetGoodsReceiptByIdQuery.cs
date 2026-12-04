using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.GoodsReceipts;

/// <summary>One goods receipt with its lines.</summary>
public sealed record GetGoodsReceiptByIdQuery(Guid GoodsReceiptId) : IQuery<GoodsReceiptResponse>;

public sealed class GetGoodsReceiptByIdQueryValidator : AbstractValidator<GetGoodsReceiptByIdQuery>
{
    public GetGoodsReceiptByIdQueryValidator()
    {
        RuleFor(x => x.GoodsReceiptId).NotEmpty();
    }
}

public sealed class GetGoodsReceiptByIdQueryHandler : IRequestHandler<GetGoodsReceiptByIdQuery, Result<GoodsReceiptResponse>>
{
    private readonly IGoodsReceiptRepository _receipts;
    private readonly IGoodsReceiptLineRepository _lines;

    public GetGoodsReceiptByIdQueryHandler(IGoodsReceiptRepository receipts, IGoodsReceiptLineRepository lines)
    {
        _receipts = receipts;
        _lines = lines;
    }

    public async Task<Result<GoodsReceiptResponse>> Handle(GetGoodsReceiptByIdQuery query, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(query.GoodsReceiptId, ct);
        if (receipt is null)
        {
            return Result<GoodsReceiptResponse>.Failure(Errors.NotFound($"Goods receipt {query.GoodsReceiptId} was not found."));
        }

        var lines = await _lines.ListAsync(l => l.GrnId == receipt.Id,
            new PaginationParams(1, 500), ct);
        return Result<GoodsReceiptResponse>.Success(GoodsReceiptResponse.From(receipt, lines.Items));
    }
}

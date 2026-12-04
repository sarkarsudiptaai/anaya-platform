using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ProductionReceipts;

/// <summary>One production receipt by id.</summary>
public sealed record GetProductionReceiptByIdQuery(Guid ProductionReceiptId) : IQuery<ProductionReceiptResponse>;

public sealed class GetProductionReceiptByIdQueryValidator : AbstractValidator<GetProductionReceiptByIdQuery>
{
    public GetProductionReceiptByIdQueryValidator()
    {
        RuleFor(x => x.ProductionReceiptId).NotEmpty();
    }
}

public sealed class GetProductionReceiptByIdQueryHandler : IRequestHandler<GetProductionReceiptByIdQuery, Result<ProductionReceiptResponse>>
{
    private readonly IProductionReceiptRepository _receipts;

    public GetProductionReceiptByIdQueryHandler(IProductionReceiptRepository receipts)
    {
        _receipts = receipts;
    }

    public async Task<Result<ProductionReceiptResponse>> Handle(GetProductionReceiptByIdQuery query, CancellationToken ct)
    {
        var receipt = await _receipts.GetByIdAsync(query.ProductionReceiptId, ct);
        if (receipt is null)
        {
            return Result<ProductionReceiptResponse>.Failure(Errors.NotFound($"Production receipt {query.ProductionReceiptId} was not found."));
        }

        return Result<ProductionReceiptResponse>.Success(ProductionReceiptResponse.From(receipt));
    }
}

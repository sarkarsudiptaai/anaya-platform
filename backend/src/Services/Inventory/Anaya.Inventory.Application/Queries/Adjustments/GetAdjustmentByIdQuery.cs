using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Adjustments;

public sealed record GetAdjustmentByIdQuery(Guid AdjustmentId) : IQuery<StockAdjustmentResponse>;

public sealed class GetAdjustmentByIdQueryValidator : AbstractValidator<GetAdjustmentByIdQuery>
{
    public GetAdjustmentByIdQueryValidator()
    {
        RuleFor(x => x.AdjustmentId).NotEmpty();
    }
}

public sealed class GetAdjustmentByIdQueryHandler : IRequestHandler<GetAdjustmentByIdQuery, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;

    public GetAdjustmentByIdQueryHandler(IStockAdjustmentRepository adjustments)
    {
        _adjustments = adjustments;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(GetAdjustmentByIdQuery query, CancellationToken ct)
    {
        var adjustment = await _adjustments.GetByIdAsync(query.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.NotFound("StockAdjustment"));
        }

        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(adjustment));
    }
}

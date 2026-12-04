using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ProductionCosts;

/// <summary>Cost of one work order — at most one record per WO.</summary>
public sealed record GetProductionCostByWorkOrderQuery(Guid WoId) : IQuery<ProductionCostResponse>;

public sealed class GetProductionCostByWorkOrderQueryValidator : AbstractValidator<GetProductionCostByWorkOrderQuery>
{
    public GetProductionCostByWorkOrderQueryValidator()
    {
        RuleFor(x => x.WoId).NotEmpty();
    }
}

public sealed class GetProductionCostByWorkOrderQueryHandler : IRequestHandler<GetProductionCostByWorkOrderQuery, Result<ProductionCostResponse>>
{
    private readonly IProductionCostRepository _costs;

    public GetProductionCostByWorkOrderQueryHandler(IProductionCostRepository costs)
    {
        _costs = costs;
    }

    public async Task<Result<ProductionCostResponse>> Handle(GetProductionCostByWorkOrderQuery query, CancellationToken ct)
    {
        var page = await _costs.ListAsync(c => c.WoId == query.WoId,
            new PaginationParams(1, 1), ct);
        var cost = page.Items.FirstOrDefault();
        if (cost is null)
        {
            return Result<ProductionCostResponse>.Failure(Errors.NotFound(
                $"No cost record exists for work order {query.WoId}."));
        }

        return Result<ProductionCostResponse>.Success(ProductionCostResponse.From(cost));
    }
}

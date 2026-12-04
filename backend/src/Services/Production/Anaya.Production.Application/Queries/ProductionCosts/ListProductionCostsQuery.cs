using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ProductionCosts;

/// <summary>Paged production-cost records, optionally filtered by costing basis.</summary>
public sealed record ListProductionCostsQuery(PaginationParams Paging, string? CostingBasis)
    : IQuery<PagedResult<ProductionCostResponse>>;

public sealed class ListProductionCostsQueryValidator : AbstractValidator<ListProductionCostsQuery>
{
    public ListProductionCostsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.CostingBasis).MaximumLength(32).When(x => x.CostingBasis is not null);
    }
}

public sealed class ListProductionCostsQueryHandler : IRequestHandler<ListProductionCostsQuery, Result<PagedResult<ProductionCostResponse>>>
{
    private readonly IProductionCostRepository _costs;

    public ListProductionCostsQueryHandler(IProductionCostRepository costs)
    {
        _costs = costs;
    }

    public async Task<Result<PagedResult<ProductionCostResponse>>> Handle(ListProductionCostsQuery query, CancellationToken ct)
    {
        var page = await _costs.ListAsync(c =>
            query.CostingBasis == null || c.CostingBasis == query.CostingBasis,
            query.Paging, ct);
        return Result<PagedResult<ProductionCostResponse>>.Success(new PagedResult<ProductionCostResponse>(
            page.Items.Select(ProductionCostResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}

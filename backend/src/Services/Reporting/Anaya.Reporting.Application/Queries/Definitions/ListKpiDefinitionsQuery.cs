using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Definitions;

/// <summary>
/// Paged KPI definition list (the D8 catalog as data). The seed runs
/// first when the tenant has no definitions yet, so the first read
/// returns all 52.
/// </summary>
public sealed record ListKpiDefinitionsQuery(PaginationParams Paging, string? Domain)
    : IQuery<PagedResult<KpiDefinitionResponse>>;

public sealed class ListKpiDefinitionsQueryValidator : AbstractValidator<ListKpiDefinitionsQuery>
{
    public ListKpiDefinitionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListKpiDefinitionsQueryHandler
    : IRequestHandler<ListKpiDefinitionsQuery, Result<PagedResult<KpiDefinitionResponse>>>
{
    private readonly IKpiDefinitionRepository _kpis;
    private readonly DefinitionSeeder _seeder;
    private readonly ITenantProvider _tenant;

    public ListKpiDefinitionsQueryHandler(IKpiDefinitionRepository kpis,
        DefinitionSeeder seeder, ITenantProvider tenant)
    {
        _kpis = kpis;
        _seeder = seeder;
        _tenant = tenant;
    }

    public async Task<Result<PagedResult<KpiDefinitionResponse>>> Handle(
        ListKpiDefinitionsQuery query, CancellationToken ct)
    {
        var seeded = await _seeder.EnsureSeededAsync(_tenant.TenantId, ct);
        if (seeded.IsFailure)
        {
            return Result<PagedResult<KpiDefinitionResponse>>.Failure(seeded.Error!);
        }

        var page = await _kpis.ListAsync(
            d => query.Domain == null || d.Domain == query.Domain,
            query.Paging, ct);
        return Result<PagedResult<KpiDefinitionResponse>>.Success(
            new PagedResult<KpiDefinitionResponse>(
                page.Items.Select(KpiDefinitionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

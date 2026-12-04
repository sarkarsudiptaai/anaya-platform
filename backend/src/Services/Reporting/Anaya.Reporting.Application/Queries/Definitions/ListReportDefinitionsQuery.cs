using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Definitions;

/// <summary>
/// Paged report definition list (the D8 catalog as data). The seed runs
/// first when the tenant has no definitions yet, so the first read
/// returns all 24.
/// </summary>
public sealed record ListReportDefinitionsQuery(PaginationParams Paging, string? Owner)
    : IQuery<PagedResult<ReportDefinitionResponse>>;

public sealed class ListReportDefinitionsQueryValidator : AbstractValidator<ListReportDefinitionsQuery>
{
    public ListReportDefinitionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListReportDefinitionsQueryHandler
    : IRequestHandler<ListReportDefinitionsQuery, Result<PagedResult<ReportDefinitionResponse>>>
{
    private readonly IReportDefinitionRepository _reports;
    private readonly DefinitionSeeder _seeder;
    private readonly ITenantProvider _tenant;

    public ListReportDefinitionsQueryHandler(IReportDefinitionRepository reports,
        DefinitionSeeder seeder, ITenantProvider tenant)
    {
        _reports = reports;
        _seeder = seeder;
        _tenant = tenant;
    }

    public async Task<Result<PagedResult<ReportDefinitionResponse>>> Handle(
        ListReportDefinitionsQuery query, CancellationToken ct)
    {
        var seeded = await _seeder.EnsureSeededAsync(_tenant.TenantId, ct);
        if (seeded.IsFailure)
        {
            return Result<PagedResult<ReportDefinitionResponse>>.Failure(seeded.Error!);
        }

        var page = await _reports.ListAsync(
            d => query.Owner == null || d.Owner == query.Owner,
            query.Paging, ct);
        return Result<PagedResult<ReportDefinitionResponse>>.Success(
            new PagedResult<ReportDefinitionResponse>(
                page.Items.Select(ReportDefinitionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

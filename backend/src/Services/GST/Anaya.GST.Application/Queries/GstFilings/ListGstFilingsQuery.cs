using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.GstFilings;

/// <summary>
/// Paged GST filing list, filterable by return type, period and status.
/// </summary>
public sealed record ListGstFilingsQuery(PaginationParams Paging, string? ReturnType,
    string? Period, string? Status) : IQuery<PagedResult<GstFilingResponse>>;

public sealed class ListGstFilingsQueryValidator : AbstractValidator<ListGstFilingsQuery>
{
    public ListGstFilingsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ReturnType).Must(t => t is null
                or Domain.GstFiling.Gstr1 or Domain.GstFiling.Gstr3B)
            .WithMessage("ReturnType must be GSTR1 or GSTR3B.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.GstFiling.Draft or Domain.GstFiling.Filed)
            .WithMessage("Status must be DRAFT or FILED.");
    }
}

public sealed class ListGstFilingsQueryHandler
    : IRequestHandler<ListGstFilingsQuery, Result<PagedResult<GstFilingResponse>>>
{
    private readonly IGstFilingRepository _filings;

    public ListGstFilingsQueryHandler(IGstFilingRepository filings)
    {
        _filings = filings;
    }

    public async Task<Result<PagedResult<GstFilingResponse>>> Handle(
        ListGstFilingsQuery query, CancellationToken ct)
    {
        var page = await _filings.ListAsync(f =>
            (query.ReturnType == null || f.ReturnType == query.ReturnType)
            && (query.Period == null || f.Period == query.Period)
            && (query.Status == null || f.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<GstFilingResponse>>.Success(
            new PagedResult<GstFilingResponse>(
                page.Items.Select(GstFilingResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.WorkCentres;

/// <summary>Paged work-centre list, optionally searched by code or name.</summary>
public sealed record ListWorkCentresQuery(PaginationParams Paging, string? Search) : IQuery<PagedResult<WorkCentreResponse>>;

public sealed class ListWorkCentresQueryValidator : AbstractValidator<ListWorkCentresQuery>
{
    public ListWorkCentresQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListWorkCentresQueryHandler : IRequestHandler<ListWorkCentresQuery, Result<PagedResult<WorkCentreResponse>>>
{
    private readonly IWorkCentreRepository _workCentres;

    public ListWorkCentresQueryHandler(IWorkCentreRepository workCentres)
    {
        _workCentres = workCentres;
    }

    public async Task<Result<PagedResult<WorkCentreResponse>>> Handle(ListWorkCentresQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _workCentres.ListAsync(w =>
            search == null || w.Code.ToLower().Contains(search) || w.Name.ToLower().Contains(search),
            query.Paging, ct);
        return Result<PagedResult<WorkCentreResponse>>.Success(new PagedResult<WorkCentreResponse>(
            page.Items.Select(WorkCentreResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}

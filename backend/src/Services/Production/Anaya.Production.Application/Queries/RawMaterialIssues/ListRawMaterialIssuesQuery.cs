using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.RawMaterialIssues;

/// <summary>Paged raw-material issues, filterable by work order or raw SKU.</summary>
public sealed record ListRawMaterialIssuesQuery(PaginationParams Paging, Guid? WoId,
    Guid? RawSkuId) : IQuery<PagedResult<RawMaterialIssueResponse>>;

public sealed class ListRawMaterialIssuesQueryValidator : AbstractValidator<ListRawMaterialIssuesQuery>
{
    public ListRawMaterialIssuesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WoId).NotEmpty().When(x => x.WoId.HasValue);
        RuleFor(x => x.RawSkuId).NotEmpty().When(x => x.RawSkuId.HasValue);
    }
}

public sealed class ListRawMaterialIssuesQueryHandler : IRequestHandler<ListRawMaterialIssuesQuery, Result<PagedResult<RawMaterialIssueResponse>>>
{
    private readonly IRawMaterialIssueRepository _issues;

    public ListRawMaterialIssuesQueryHandler(IRawMaterialIssueRepository issues)
    {
        _issues = issues;
    }

    public async Task<Result<PagedResult<RawMaterialIssueResponse>>> Handle(ListRawMaterialIssuesQuery query, CancellationToken ct)
    {
        var page = await _issues.ListAsync(i =>
            (!query.WoId.HasValue || i.WoId == query.WoId.Value)
            && (!query.RawSkuId.HasValue || i.RawSkuId == query.RawSkuId.Value),
            query.Paging, ct);
        return Result<PagedResult<RawMaterialIssueResponse>>.Success(new PagedResult<RawMaterialIssueResponse>(
            page.Items.Select(RawMaterialIssueResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}

using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.ThreeWayMatches;

/// <summary>Paged 3-way-match list.</summary>
public sealed record ListThreeWayMatchesQuery(PaginationParams Paging, Guid? PurchaseOrderId,
    Guid? InvoiceId, string? Status) : IQuery<PagedResult<ThreeWayMatchResponse>>;

public sealed class ListThreeWayMatchesQueryValidator : AbstractValidator<ListThreeWayMatchesQuery>
{
    public ListThreeWayMatchesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PurchaseOrderId).NotEmpty().When(x => x.PurchaseOrderId.HasValue);
        RuleFor(x => x.InvoiceId).NotEmpty().When(x => x.InvoiceId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ThreeWayMatch.Matched or Domain.ThreeWayMatch.Mismatch)
            .WithMessage("Status must be MATCHED or MISMATCH.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListThreeWayMatchesQueryHandler : IRequestHandler<ListThreeWayMatchesQuery, Result<PagedResult<ThreeWayMatchResponse>>>
{
    private readonly IThreeWayMatchRepository _matches;

    public ListThreeWayMatchesQueryHandler(IThreeWayMatchRepository matches)
    {
        _matches = matches;
    }

    public async Task<Result<PagedResult<ThreeWayMatchResponse>>> Handle(ListThreeWayMatchesQuery query, CancellationToken ct)
    {
        var page = await _matches.ListAsync(m =>
            (!query.PurchaseOrderId.HasValue || m.PoId == query.PurchaseOrderId.Value)
            && (!query.InvoiceId.HasValue || m.InvoiceId == query.InvoiceId.Value)
            && (query.Status == null || m.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ThreeWayMatchResponse>>.Success(new PagedResult<ThreeWayMatchResponse>(
            page.Items.Select(ThreeWayMatchResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

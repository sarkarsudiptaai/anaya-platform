using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.EWayBills;

/// <summary>
/// Paged e-way bill list, filterable by document and status.
/// </summary>
public sealed record ListEWayBillsQuery(PaginationParams Paging, string? DocumentType,
    Guid? DocumentId, string? Status) : IQuery<PagedResult<EWayBillResponse>>;

public sealed class ListEWayBillsQueryValidator : AbstractValidator<ListEWayBillsQuery>
{
    public ListEWayBillsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.DocumentId).NotEmpty().When(x => x.DocumentId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.EWayBill.Active or Domain.EWayBill.Expired
                or Domain.EWayBill.Cancelled)
            .WithMessage("Status must be ACTIVE, EXPIRED or CANCELLED.");
    }
}

public sealed class ListEWayBillsQueryHandler
    : IRequestHandler<ListEWayBillsQuery, Result<PagedResult<EWayBillResponse>>>
{
    private readonly IEWayBillRepository _bills;

    public ListEWayBillsQueryHandler(IEWayBillRepository bills)
    {
        _bills = bills;
    }

    public async Task<Result<PagedResult<EWayBillResponse>>> Handle(
        ListEWayBillsQuery query, CancellationToken ct)
    {
        var page = await _bills.ListAsync(b =>
            (query.DocumentType == null || b.DocumentType == query.DocumentType)
            && (query.DocumentId == null || b.DocumentId == query.DocumentId)
            && (query.Status == null || b.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<EWayBillResponse>>.Success(
            new PagedResult<EWayBillResponse>(
                page.Items.Select(EWayBillResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

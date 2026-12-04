using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Receivables;

/// <summary>
/// Paged receivable list, filterable by status, B2B customer and order.
/// </summary>
public sealed record ListReceivablesQuery(PaginationParams Paging, string? Status,
    Guid? B2bCustomerId, Guid? OrderId) : IQuery<PagedResult<ReceivableResponse>>;

public sealed class ListReceivablesQueryValidator : AbstractValidator<ListReceivablesQuery>
{
    public ListReceivablesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Receivable.Open or Domain.Receivable.Partial
                or Domain.Receivable.Paid or Domain.Receivable.Overdue)
            .WithMessage("Status must be OPEN, PARTIAL, PAID or OVERDUE.");
        RuleFor(x => x.B2bCustomerId).NotEmpty().When(x => x.B2bCustomerId.HasValue);
        RuleFor(x => x.OrderId).NotEmpty().When(x => x.OrderId.HasValue);
    }
}

public sealed class ListReceivablesQueryHandler
    : IRequestHandler<ListReceivablesQuery, Result<PagedResult<ReceivableResponse>>>
{
    private readonly IReceivableRepository _receivables;

    public ListReceivablesQueryHandler(IReceivableRepository receivables)
    {
        _receivables = receivables;
    }

    public async Task<Result<PagedResult<ReceivableResponse>>> Handle(
        ListReceivablesQuery query, CancellationToken ct)
    {
        var page = await _receivables.ListAsync(r =>
            (query.Status == null || r.Status == query.Status)
            && (query.B2bCustomerId == null || r.B2bCustomerId == query.B2bCustomerId)
            && (query.OrderId == null || r.OrderId == query.OrderId),
            query.Paging, ct);
        return Result<PagedResult<ReceivableResponse>>.Success(
            new PagedResult<ReceivableResponse>(
                page.Items.Select(ReceivableResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

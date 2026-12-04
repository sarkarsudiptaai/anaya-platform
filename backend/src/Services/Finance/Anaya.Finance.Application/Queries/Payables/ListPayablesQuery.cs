using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Payables;

/// <summary>
/// Paged payable list, filterable by status and supplier.
/// </summary>
public sealed record ListPayablesQuery(PaginationParams Paging, string? Status,
    Guid? SupplierId) : IQuery<PagedResult<PayableResponse>>;

public sealed class ListPayablesQueryValidator : AbstractValidator<ListPayablesQuery>
{
    public ListPayablesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Payable.Open or Domain.Payable.Partial
                or Domain.Payable.Paid or Domain.Payable.Overdue)
            .WithMessage("Status must be OPEN, PARTIAL, PAID or OVERDUE.");
        RuleFor(x => x.SupplierId).NotEmpty().When(x => x.SupplierId.HasValue);
    }
}

public sealed class ListPayablesQueryHandler
    : IRequestHandler<ListPayablesQuery, Result<PagedResult<PayableResponse>>>
{
    private readonly IPayableRepository _payables;

    public ListPayablesQueryHandler(IPayableRepository payables)
    {
        _payables = payables;
    }

    public async Task<Result<PagedResult<PayableResponse>>> Handle(ListPayablesQuery query,
        CancellationToken ct)
    {
        var page = await _payables.ListAsync(p =>
            (query.Status == null || p.Status == query.Status)
            && (query.SupplierId == null || p.SupplierId == query.SupplierId),
            query.Paging, ct);
        return Result<PagedResult<PayableResponse>>.Success(
            new PagedResult<PayableResponse>(
                page.Items.Select(PayableResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

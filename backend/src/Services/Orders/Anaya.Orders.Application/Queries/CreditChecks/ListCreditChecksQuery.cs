using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.CreditChecks;

/// <summary>
/// Paged credit-check history, filterable by B2B customer, order and result.
/// The latest check for an order is the one that gates confirmation.
/// </summary>
public sealed record ListCreditChecksQuery(PaginationParams Paging, Guid? B2bCustomerId,
    Guid? OrderId, string? Result) : IQuery<PagedResult<CreditCheckResponse>>;

public sealed class ListCreditChecksQueryValidator
    : AbstractValidator<ListCreditChecksQuery>
{
    public ListCreditChecksQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.B2bCustomerId).NotEmpty().When(x => x.B2bCustomerId.HasValue);
        RuleFor(x => x.OrderId).NotEmpty().When(x => x.OrderId.HasValue);
        RuleFor(x => x.Result).Must(s => s is null || s is Domain.CreditCheck.Approved
                or Domain.CreditCheck.Blocked)
            .WithMessage("Result must be APPROVED or BLOCKED.");
    }
}

public sealed class ListCreditChecksQueryHandler
    : IRequestHandler<ListCreditChecksQuery, Result<PagedResult<CreditCheckResponse>>>
{
    private readonly ICreditCheckRepository _checks;

    public ListCreditChecksQueryHandler(ICreditCheckRepository checks)
    {
        _checks = checks;
    }

    public async Task<Result<PagedResult<CreditCheckResponse>>> Handle(
        ListCreditChecksQuery query, CancellationToken ct)
    {
        var page = await _checks.ListAsync(c =>
            (!query.B2bCustomerId.HasValue || c.B2bCustomerId == query.B2bCustomerId.Value)
            && (!query.OrderId.HasValue || c.OrderId == query.OrderId.Value)
            && (query.Result == null || c.Result == query.Result),
            query.Paging, ct);
        return Result<PagedResult<CreditCheckResponse>>.Success(
            new PagedResult<CreditCheckResponse>(
                page.Items.Select(CreditCheckResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

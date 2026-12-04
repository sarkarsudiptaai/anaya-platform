using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.Customers;

/// <summary>
/// Paged customer list, filterable by status and by a free-text search
/// across code, phone and email (substring match, translated to SQL).
/// </summary>
public sealed record ListCustomersQuery(PaginationParams Paging, string? Status,
    string? Search) : IQuery<PagedResult<CustomerResponse>>;

public sealed class ListCustomersQueryValidator : AbstractValidator<ListCustomersQuery>
{
    public ListCustomersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Customer.Active or Domain.Customer.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.");
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListCustomersQueryHandler
    : IRequestHandler<ListCustomersQuery, Result<PagedResult<CustomerResponse>>>
{
    private readonly ICustomerRepository _customers;

    public ListCustomersQueryHandler(ICustomerRepository customers)
    {
        _customers = customers;
    }

    public async Task<Result<PagedResult<CustomerResponse>>> Handle(ListCustomersQuery query,
        CancellationToken ct)
    {
        var page = await _customers.ListAsync(c =>
            (query.Status == null || c.Status == query.Status)
            && (query.Search == null
                || c.Code.Contains(query.Search)
                || (c.Phone != null && c.Phone.Contains(query.Search))
                || (c.Email != null && c.Email.Contains(query.Search))),
            query.Paging, ct);
        return Result<PagedResult<CustomerResponse>>.Success(new PagedResult<CustomerResponse>(
            page.Items.Select(CustomerResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}

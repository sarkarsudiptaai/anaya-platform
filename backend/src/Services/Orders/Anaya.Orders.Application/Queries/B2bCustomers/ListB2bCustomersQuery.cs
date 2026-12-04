using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.B2bCustomers;

/// <summary>Paged B2B customer list, filterable by status.</summary>
public sealed record ListB2bCustomersQuery(PaginationParams Paging, string? Status)
    : IQuery<PagedResult<B2bCustomerResponse>>;

public sealed class ListB2bCustomersQueryValidator
    : AbstractValidator<ListB2bCustomersQuery>
{
    public ListB2bCustomersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.B2bCustomer.Active
                or Domain.B2bCustomer.Blocked or Domain.B2bCustomer.Inactive)
            .WithMessage("Status must be ACTIVE, BLOCKED or INACTIVE.");
    }
}

public sealed class ListB2bCustomersQueryHandler
    : IRequestHandler<ListB2bCustomersQuery, Result<PagedResult<B2bCustomerResponse>>>
{
    private readonly IB2bCustomerRepository _customers;

    public ListB2bCustomersQueryHandler(IB2bCustomerRepository customers)
    {
        _customers = customers;
    }

    public async Task<Result<PagedResult<B2bCustomerResponse>>> Handle(
        ListB2bCustomersQuery query, CancellationToken ct)
    {
        var page = await _customers.ListAsync(
            c => query.Status == null || c.Status == query.Status,
            query.Paging, ct);
        return Result<PagedResult<B2bCustomerResponse>>.Success(
            new PagedResult<B2bCustomerResponse>(
                page.Items.Select(B2bCustomerResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

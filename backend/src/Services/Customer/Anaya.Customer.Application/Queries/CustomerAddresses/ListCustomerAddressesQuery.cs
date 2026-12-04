using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.CustomerAddresses;

/// <summary>Paged addresses for one customer, filterable by address type.</summary>
public sealed record ListCustomerAddressesQuery(PaginationParams Paging, Guid CustomerId,
    string? AddressType) : IQuery<PagedResult<CustomerAddressResponse>>;

public sealed class ListCustomerAddressesQueryValidator
    : AbstractValidator<ListCustomerAddressesQuery>
{
    public ListCustomerAddressesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.AddressType).Must(s => s is null
                or Domain.CustomerAddress.Home
                or Domain.CustomerAddress.Work
                or Domain.CustomerAddress.Other)
            .WithMessage("AddressType must be HOME, WORK or OTHER.");
    }
}

public sealed class ListCustomerAddressesQueryHandler
    : IRequestHandler<ListCustomerAddressesQuery, Result<PagedResult<CustomerAddressResponse>>>
{
    private readonly ICustomerAddressRepository _addresses;

    public ListCustomerAddressesQueryHandler(ICustomerAddressRepository addresses)
    {
        _addresses = addresses;
    }

    public async Task<Result<PagedResult<CustomerAddressResponse>>> Handle(
        ListCustomerAddressesQuery query, CancellationToken ct)
    {
        var page = await _addresses.ListAsync(a =>
            a.CustomerId == query.CustomerId
            && (query.AddressType == null || a.AddressType == query.AddressType),
            query.Paging, ct);
        return Result<PagedResult<CustomerAddressResponse>>.Success(
            new PagedResult<CustomerAddressResponse>(
                page.Items.Select(CustomerAddressResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

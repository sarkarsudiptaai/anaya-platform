using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.B2bCustomers;

public sealed record GetB2bCustomerByIdQuery(Guid B2bCustomerId)
    : IQuery<B2bCustomerResponse>;

public sealed class GetB2bCustomerByIdQueryValidator
    : AbstractValidator<GetB2bCustomerByIdQuery>
{
    public GetB2bCustomerByIdQueryValidator()
    {
        RuleFor(x => x.B2bCustomerId).NotEmpty();
    }
}

public sealed class GetB2bCustomerByIdQueryHandler
    : IRequestHandler<GetB2bCustomerByIdQuery, Result<B2bCustomerResponse>>
{
    private readonly IB2bCustomerRepository _customers;

    public GetB2bCustomerByIdQueryHandler(IB2bCustomerRepository customers)
    {
        _customers = customers;
    }

    public async Task<Result<B2bCustomerResponse>> Handle(GetB2bCustomerByIdQuery query,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(query.B2bCustomerId, ct);
        if (customer is null)
        {
            return Result<B2bCustomerResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        return Result<B2bCustomerResponse>.Success(B2bCustomerResponse.From(customer));
    }
}

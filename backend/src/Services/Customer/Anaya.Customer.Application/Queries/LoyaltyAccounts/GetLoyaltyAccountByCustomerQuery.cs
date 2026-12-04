using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.LoyaltyAccounts;

/// <summary>Finds the one loyalty account for a customer (customer_id is UNIQUE).</summary>
public sealed record GetLoyaltyAccountByCustomerQuery(Guid CustomerId)
    : IQuery<LoyaltyAccountResponse>;

public sealed class GetLoyaltyAccountByCustomerQueryValidator
    : AbstractValidator<GetLoyaltyAccountByCustomerQuery>
{
    public GetLoyaltyAccountByCustomerQueryValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public sealed class GetLoyaltyAccountByCustomerQueryHandler
    : IRequestHandler<GetLoyaltyAccountByCustomerQuery, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;

    public GetLoyaltyAccountByCustomerQueryHandler(ILoyaltyAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<LoyaltyAccountResponse>> Handle(
        GetLoyaltyAccountByCustomerQuery query, CancellationToken ct)
    {
        var account = await _accounts.GetByCustomerIdAsync(query.CustomerId, ct);
        if (account is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(
                Errors.NotFound("LoyaltyAccount for customer"));
        }

        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}

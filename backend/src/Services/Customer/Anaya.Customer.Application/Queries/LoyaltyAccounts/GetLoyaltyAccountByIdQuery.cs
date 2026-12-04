using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.LoyaltyAccounts;

public sealed record GetLoyaltyAccountByIdQuery(Guid LoyaltyAccountId)
    : IQuery<LoyaltyAccountResponse>;

public sealed class GetLoyaltyAccountByIdQueryValidator
    : AbstractValidator<GetLoyaltyAccountByIdQuery>
{
    public GetLoyaltyAccountByIdQueryValidator()
    {
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
    }
}

public sealed class GetLoyaltyAccountByIdQueryHandler
    : IRequestHandler<GetLoyaltyAccountByIdQuery, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;

    public GetLoyaltyAccountByIdQueryHandler(ILoyaltyAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<LoyaltyAccountResponse>> Handle(GetLoyaltyAccountByIdQuery query,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(query.LoyaltyAccountId, ct);
        if (account is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("LoyaltyAccount"));
        }

        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}

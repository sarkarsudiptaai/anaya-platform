using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.BankAccounts;

public sealed record GetBankAccountByIdQuery(Guid BankAccountId)
    : IQuery<BankAccountResponse>;

public sealed class GetBankAccountByIdQueryValidator
    : AbstractValidator<GetBankAccountByIdQuery>
{
    public GetBankAccountByIdQueryValidator()
    {
        RuleFor(x => x.BankAccountId).NotEmpty();
    }
}

public sealed class GetBankAccountByIdQueryHandler
    : IRequestHandler<GetBankAccountByIdQuery, Result<BankAccountResponse>>
{
    private readonly IBankAccountRepository _accounts;

    public GetBankAccountByIdQueryHandler(IBankAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<BankAccountResponse>> Handle(GetBankAccountByIdQuery query,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(query.BankAccountId, ct);
        if (account is null)
        {
            return Result<BankAccountResponse>.Failure(Errors.NotFound("BankAccount"));
        }

        return Result<BankAccountResponse>.Success(BankAccountResponse.From(account));
    }
}

using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.BankAccounts;

/// <summary>Reactivates an INACTIVE bank account.</summary>
public sealed record ActivateBankAccountCommand(Guid BankAccountId)
    : ICommand<BankAccountResponse>;

public sealed class ActivateBankAccountCommandValidator
    : AbstractValidator<ActivateBankAccountCommand>
{
    public ActivateBankAccountCommandValidator()
    {
        RuleFor(x => x.BankAccountId).NotEmpty();
    }
}

public sealed class ActivateBankAccountCommandHandler
    : IRequestHandler<ActivateBankAccountCommand, Result<BankAccountResponse>>
{
    private readonly IBankAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public ActivateBankAccountCommandHandler(IBankAccountRepository accounts,
        IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<BankAccountResponse>> Handle(ActivateBankAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.BankAccountId, ct);
        if (account is null)
        {
            return Result<BankAccountResponse>.Failure(Errors.NotFound("BankAccount"));
        }

        var activated = account.Activate();
        if (activated.IsFailure)
        {
            return Result<BankAccountResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<BankAccountResponse>.Success(BankAccountResponse.From(account));
    }
}

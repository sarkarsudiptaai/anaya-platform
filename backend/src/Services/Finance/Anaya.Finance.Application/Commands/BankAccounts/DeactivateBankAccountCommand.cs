using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.BankAccounts;

/// <summary>
/// Deactivates an ACTIVE bank account. Deactivation is the normal way to
/// retire an account that has settlements against it.
/// </summary>
public sealed record DeactivateBankAccountCommand(Guid BankAccountId)
    : ICommand<BankAccountResponse>;

public sealed class DeactivateBankAccountCommandValidator
    : AbstractValidator<DeactivateBankAccountCommand>
{
    public DeactivateBankAccountCommandValidator()
    {
        RuleFor(x => x.BankAccountId).NotEmpty();
    }
}

public sealed class DeactivateBankAccountCommandHandler
    : IRequestHandler<DeactivateBankAccountCommand, Result<BankAccountResponse>>
{
    private readonly IBankAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public DeactivateBankAccountCommandHandler(IBankAccountRepository accounts,
        IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<BankAccountResponse>> Handle(DeactivateBankAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.BankAccountId, ct);
        if (account is null)
        {
            return Result<BankAccountResponse>.Failure(Errors.NotFound("BankAccount"));
        }

        var deactivated = account.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<BankAccountResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<BankAccountResponse>.Success(BankAccountResponse.From(account));
    }
}

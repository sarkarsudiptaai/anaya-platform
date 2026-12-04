using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.BankAccounts;

/// <summary>
/// Deletes a bank account. Unguarded: no table references a bank account
/// in the DDL (settlements carry no bank_account_id), so there is nothing
/// in use to check. Deactivation is still the normal way to retire an
/// account with history.
/// </summary>
public sealed record DeleteBankAccountCommand(Guid BankAccountId) : ICommand;

public sealed class DeleteBankAccountCommandValidator
    : AbstractValidator<DeleteBankAccountCommand>
{
    public DeleteBankAccountCommandValidator()
    {
        RuleFor(x => x.BankAccountId).NotEmpty();
    }
}

public sealed class DeleteBankAccountCommandHandler
    : IRequestHandler<DeleteBankAccountCommand, Result>
{
    private readonly IBankAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public DeleteBankAccountCommandHandler(IBankAccountRepository accounts, IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteBankAccountCommand cmd, CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.BankAccountId, ct);
        if (account is null)
        {
            return Result.Failure(Errors.NotFound("BankAccount"));
        }

        _accounts.Remove(account);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

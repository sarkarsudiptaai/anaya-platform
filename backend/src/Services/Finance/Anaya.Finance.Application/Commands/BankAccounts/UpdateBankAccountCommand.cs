using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.BankAccounts;

/// <summary>Full replace of a bank account's editable fields (PUT semantics).</summary>
public sealed record UpdateBankAccountCommand(Guid BankAccountId,
    UpdateBankAccountRequest Request) : ICommand<BankAccountResponse>;

public sealed class UpdateBankAccountCommandValidator
    : AbstractValidator<UpdateBankAccountCommand>
{
    public UpdateBankAccountCommandValidator()
    {
        RuleFor(x => x.BankAccountId).NotEmpty();
        RuleFor(x => x.Request.BankName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.AccountNumberMasked).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Ifsc).MaximumLength(32)
            .When(x => x.Request.Ifsc is not null);
    }
}

public sealed class UpdateBankAccountCommandHandler
    : IRequestHandler<UpdateBankAccountCommand, Result<BankAccountResponse>>
{
    private readonly IBankAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public UpdateBankAccountCommandHandler(IBankAccountRepository accounts, IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<BankAccountResponse>> Handle(UpdateBankAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.BankAccountId, ct);
        if (account is null)
        {
            return Result<BankAccountResponse>.Failure(Errors.NotFound("BankAccount"));
        }

        var updated = account.Update(cmd.Request.BankName,
            cmd.Request.AccountNumberMasked, cmd.Request.Ifsc);
        if (updated.IsFailure)
        {
            return Result<BankAccountResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<BankAccountResponse>.Success(BankAccountResponse.From(account));
    }
}

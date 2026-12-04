using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.BankAccounts;

/// <summary>
/// Creates an ACTIVE bank account. Only the masked account number is
/// stored, never the full number. Emits <c>BankAccountCreated</c>.
/// </summary>
public sealed record CreateBankAccountCommand(CreateBankAccountRequest Request)
    : ICommand<BankAccountResponse>;

public sealed class CreateBankAccountCommandValidator
    : AbstractValidator<CreateBankAccountCommand>
{
    public CreateBankAccountCommandValidator()
    {
        RuleFor(x => x.Request.BankName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.AccountNumberMasked).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Ifsc).MaximumLength(32)
            .When(x => x.Request.Ifsc is not null);
    }
}

public sealed class CreateBankAccountCommandHandler
    : IRequestHandler<CreateBankAccountCommand, Result<BankAccountResponse>>
{
    private readonly IBankAccountRepository _accounts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateBankAccountCommandHandler(IBankAccountRepository accounts,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _accounts = accounts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<BankAccountResponse>> Handle(CreateBankAccountCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.BankAccount.Create(request.BankName,
            request.AccountNumberMasked, request.Ifsc);
        if (created.IsFailure)
        {
            return Result<BankAccountResponse>.Failure(created.Error!);
        }

        var account = created.Value!;
        _accounts.Add(account);

        await _outbox.AddAsync("BankAccount", account.Id, nameof(BankAccountCreated),
            new BankAccountCreated(_tenant.TenantId, account.Id, account.BankName,
                account.AccountNumberMasked, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<BankAccountResponse>.Success(BankAccountResponse.From(account));
    }
}

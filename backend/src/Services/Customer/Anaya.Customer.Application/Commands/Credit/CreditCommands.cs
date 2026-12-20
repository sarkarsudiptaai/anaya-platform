using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Credit;

// Slice 10 Part A: udhaar (customer credit). The account/limit/balance
// live in Customer for till linking (Part B, S-E13.5); Finance receivable
// posting is Slice 12. Fail-closed: unknown/inactive customer, no credit
// account, blocked account, or over-limit debit all refuse.

/// <summary>Sets (or opens) the udhaar limit. Permission-gated to
/// customer.credit.manage at the API; audited.</summary>
public sealed record SetCreditLimitCommand(Guid CustomerId, Guid ActorId,
    SetCreditLimitRequest Request) : ICommand<CreditAccountResponse>;

public sealed class SetCreditLimitCommandValidator
    : AbstractValidator<SetCreditLimitCommand>
{
    public SetCreditLimitCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.CreditLimit).GreaterThanOrEqualTo(0);
    }
}

public sealed class SetCreditLimitCommandHandler
    : IRequestHandler<SetCreditLimitCommand, Result<CreditAccountResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ICustomerCreditAccountRepository _accounts;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public SetCreditLimitCommandHandler(ICustomerRepository customers,
        ICustomerCreditAccountRepository accounts, ICustomerAuditLogRepository audit,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers;
        _accounts = accounts;
        _audit = audit;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CreditAccountResponse>> Handle(SetCreditLimitCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CreditAccountResponse>.Failure(Errors.NotFound("Customer"));
        }

        if (customer.Status is Domain.Customer.Merged or Domain.Customer.Erased)
        {
            return Result<CreditAccountResponse>.Failure(Errors.Validation(
                $"Credit cannot be set for a {customer.Status} customer."));
        }

        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        if (account is null)
        {
            var created = CustomerCreditAccount.Create(customer.Id,
                cmd.Request.CreditLimit);
            if (created.IsFailure)
            {
                return Result<CreditAccountResponse>.Failure(created.Error!);
            }

            account = created.Value!;
            _accounts.Add(account);
        }
        else
        {
            var set = account.SetLimit(cmd.Request.CreditLimit);
            if (set.IsFailure)
            {
                return Result<CreditAccountResponse>.Failure(set.Error!);
            }
        }

        var audit = CustomerAuditLog.Create(customer.Id, CustomerAuditLog.CreditLimit,
            cmd.ActorId, null, cmd.Request.Reason,
            $"limit={cmd.Request.CreditLimit} due={account.BalanceDue}");
        if (audit.IsSuccess)
        {
            _audit.Add(audit.Value!);
        }

        await _outbox.AddAsync("CustomerCreditAccount", account.Id,
            nameof(CustomerCreditLimitChanged),
            new CustomerCreditLimitChanged(_tenant.TenantId, customer.Id,
                account.CreditLimit, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CreditAccountResponse>.Success(CreditAccountResponse.From(account));
    }
}

public sealed record CreditDebitCommand(Guid CustomerId, CreditDebitRequest Request)
    : ICommand<CreditAccountResponse>;

public sealed record CreditRepayCommand(Guid CustomerId, CreditRepayRequest Request)
    : ICommand<CreditAccountResponse>;

public sealed class CreditDebitCommandValidator : AbstractValidator<CreditDebitCommand>
{
    public CreditDebitCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.IdempotencyKey).MaximumLength(128)
            .When(x => x.Request.IdempotencyKey is not null);
    }
}

public sealed class CreditRepayCommandValidator : AbstractValidator<CreditRepayCommand>
{
    public CreditRepayCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.IdempotencyKey).MaximumLength(128)
            .When(x => x.Request.IdempotencyKey is not null);
    }
}

public sealed class CreditMovementHandler
    : IRequestHandler<CreditDebitCommand, Result<CreditAccountResponse>>,
      IRequestHandler<CreditRepayCommand, Result<CreditAccountResponse>>
{
    private readonly ICustomerCreditAccountRepository _accounts;
    private readonly ICustomerCreditTransactionRepository _txns;
    private readonly LoyaltyPostingService _posting;
    private readonly LoyaltyOptions _options;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreditMovementHandler(ICustomerCreditAccountRepository accounts,
        ICustomerCreditTransactionRepository txns, LoyaltyPostingService posting,
        LoyaltyOptions options, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _accounts = accounts;
        _txns = txns;
        _posting = posting;
        _options = options;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CreditAccountResponse>> Handle(CreditDebitCommand cmd,
        CancellationToken ct)
    {
        var resolved = await ResolveAsync(cmd.CustomerId, cmd.Request.IdempotencyKey, ct);
        if (resolved.Error is not null)
        {
            return Result<CreditAccountResponse>.Failure(resolved.Error);
        }

        if (resolved.Replayed is not null)
        {
            return Result<CreditAccountResponse>.Success(resolved.Replayed);
        }

        var (customer, account) = (resolved.Customer!, resolved.Account!);
        var now = DateTimeOffset.UtcNow;
        var debited = account.Debit(cmd.Request.Amount, now);
        if (debited.IsFailure)
        {
            return Result<CreditAccountResponse>.Failure(debited.Error!);
        }

        var dueDays = cmd.Request.DueDays ?? _options.CreditDueDays;
        var txn = CustomerCreditTransaction.Create(account.Id, customer.Id,
            cmd.Request.SaleId, CustomerCreditTransaction.Debit, cmd.Request.Amount,
            account.BalanceDue, DateOnly.FromDateTime(now.UtcDateTime).AddDays(dueDays),
            cmd.Request.IdempotencyKey, cmd.Request.Reason);
        if (txn.IsFailure)
        {
            return Result<CreditAccountResponse>.Failure(txn.Error!);
        }

        _txns.Add(txn.Value!);
        await _outbox.AddAsync("CustomerCreditAccount", account.Id,
            nameof(CustomerCreditDebited),
            new CustomerCreditDebited(_tenant.TenantId, customer.Id, cmd.Request.SaleId,
                cmd.Request.Amount, account.BalanceDue, now), ct);
        return await SaveAsync(account, ct);
    }

    public async Task<Result<CreditAccountResponse>> Handle(CreditRepayCommand cmd,
        CancellationToken ct)
    {
        var resolved = await ResolveAsync(cmd.CustomerId, cmd.Request.IdempotencyKey, ct);
        if (resolved.Error is not null)
        {
            return Result<CreditAccountResponse>.Failure(resolved.Error);
        }

        if (resolved.Replayed is not null)
        {
            return Result<CreditAccountResponse>.Success(resolved.Replayed);
        }

        var (customer, account) = (resolved.Customer!, resolved.Account!);
        var now = DateTimeOffset.UtcNow;
        var repaid = account.Repay(cmd.Request.Amount, now);
        if (repaid.IsFailure)
        {
            return Result<CreditAccountResponse>.Failure(repaid.Error!);
        }

        // FIFO allocation to open debits (oldest due first) drives ageing.
        var remaining = cmd.Request.Amount;
        var open = (await RepoPaging.ListAllAsync(_txns,
                t => t.CreditAccountId == account.Id && t.RemainingAmount > 0, ct))
            .OrderBy(t => t.DueDate).ThenBy(t => t.CreatedAt).ToList();
        foreach (var debit in open)
        {
            if (remaining <= 0)
            {
                break;
            }

            remaining -= debit.Allocate(remaining);
        }

        var txn = CustomerCreditTransaction.Create(account.Id, customer.Id, null,
            CustomerCreditTransaction.Repayment, cmd.Request.Amount, account.BalanceDue,
            null, cmd.Request.IdempotencyKey, cmd.Request.Reason);
        if (txn.IsFailure)
        {
            return Result<CreditAccountResponse>.Failure(txn.Error!);
        }

        _txns.Add(txn.Value!);
        await _outbox.AddAsync("CustomerCreditAccount", account.Id,
            nameof(CustomerCreditRepaid),
            new CustomerCreditRepaid(_tenant.TenantId, customer.Id, cmd.Request.Amount,
                account.BalanceDue, now), ct);
        return await SaveAsync(account, ct);
    }

    private async Task<(Domain.Customer? Customer, CustomerCreditAccount? Account,
        CreditAccountResponse? Replayed, Error? Error)> ResolveAsync(
        Guid customerId, string? idempotencyKey, CancellationToken ct)
    {
        var customer = await _posting.ResolveCustomerAsync(customerId, ct);
        if (customer is null)
        {
            return (null, null, null, Errors.NotFound("Customer"));
        }

        if (customer.Status != Domain.Customer.Active)
        {
            return (null, null, null, Errors.Validation(
                "Udhaar refused: customer is not ACTIVE (fail-closed)."));
        }

        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        if (account is null)
        {
            return (null, null, null, Errors.Validation(
                "Udhaar refused: no credit account/limit for this customer (fail-closed)."));
        }

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await _txns.GetByIdempotencyKeyAsync(idempotencyKey.Trim(), ct);
            if (existing is not null)
            {
                if (existing.CreditAccountId != account.Id)
                {
                    return (null, null, null, Errors.Conflict(
                        "IdempotencyKey was already used for a different credit account."));
                }

                return (customer, account, CreditAccountResponse.From(account), null);
            }
        }

        return (customer, account, null, null);
    }

    private async Task<Result<CreditAccountResponse>> SaveAsync(
        CustomerCreditAccount account, CancellationToken ct)
    {
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<CreditAccountResponse>.Failure(Errors.Conflict(
                "Credit account changed concurrently; retry against the fresh balance."));
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CreditAccountResponse>.Failure(Errors.Conflict(
                "IdempotencyKey was already used."));
        }

        return Result<CreditAccountResponse>.Success(CreditAccountResponse.From(account));
    }
}

using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Customers;

// Slice 10 Part A (S-E13.1): phone-first identity commands. D-3 FROZEN by
// Babi 2026-12-20 — normalised mobile is the identity key.

/// <summary>Quick-create by phone (till): existing number is a 409 carrying
/// the existing id — the till attaches that customer, never duplicates.</summary>
public sealed record QuickCreateCustomerCommand(QuickCreateCustomerRequest Request)
    : ICommand<CustomerResponse>;

public sealed class QuickCreateCustomerCommandValidator
    : AbstractValidator<QuickCreateCustomerCommand>
{
    public QuickCreateCustomerCommandValidator()
    {
        RuleFor(x => x.Request.Phone).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.FullName).MaximumLength(200)
            .When(x => x.Request.FullName is not null);
    }
}

public sealed class QuickCreateCustomerCommandHandler
    : IRequestHandler<QuickCreateCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly CustomerIdentityOptions _identity;

    public QuickCreateCustomerCommandHandler(ICustomerRepository customers,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        CustomerIdentityOptions identity)
    {
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _identity = identity;
    }

    public async Task<Result<CustomerResponse>> Handle(QuickCreateCustomerCommand cmd,
        CancellationToken ct)
    {
        var normalised = PhoneNumber.Normalize(cmd.Request.Phone,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Result<CustomerResponse>.Failure(normalised.Error!);
        }

        var existing = await _customers.GetByPhoneAsync(normalised.Value!, ct);
        if (existing is not null)
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer with phone {PhoneNumber.Mask(normalised.Value)} " +
                $"already exists: {existing.Id}."));
        }

        var created = Domain.Customer.QuickCreate(cmd.Request.Phone, cmd.Request.FullName,
            cmd.Request.MarketingConsent, cmd.Request.ConsentSource,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (created.IsFailure)
        {
            return Result<CustomerResponse>.Failure(created.Error!);
        }

        var customer = created.Value!;
        _customers.Add(customer);
        await _outbox.AddAsync("Customer", customer.Id, nameof(CustomerCreated),
            new CustomerCreated(_tenant.TenantId, customer.Id, customer.Code,
                customer.FullName, DateTimeOffset.UtcNow, customer.Phone,
                customer.MarketingConsent), ct);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer with phone {PhoneNumber.Mask(normalised.Value)} already exists."));
        }

        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}

/// <summary>Consent + preferences capture. Opt-out is honoured by campaign
/// issuance; every change is audited and emitted.</summary>
public sealed record SetConsentCommand(Guid CustomerId, Guid ActorId,
    ConsentRequest Request) : ICommand<CustomerResponse>;

public sealed class SetConsentCommandValidator : AbstractValidator<SetConsentCommand>
{
    public SetConsentCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.Source).MaximumLength(64)
            .When(x => x.Request.Source is not null);
    }
}

public sealed class SetConsentCommandHandler
    : IRequestHandler<SetConsentCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public SetConsentCommandHandler(ICustomerRepository customers,
        ICustomerAuditLogRepository audit, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _customers = customers;
        _audit = audit;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CustomerResponse>> Handle(SetConsentCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var set = customer.SetConsent(cmd.Request.MarketingConsent, cmd.Request.Source,
            cmd.Request.PreferredChannel, cmd.Request.PreferredLanguage);
        if (set.IsFailure)
        {
            return Result<CustomerResponse>.Failure(set.Error!);
        }

        var audit = CustomerAuditLog.Create(customer.Id, CustomerAuditLog.Consent,
            cmd.ActorId, null, cmd.Request.Source,
            $"marketingConsent={cmd.Request.MarketingConsent}");
        if (audit.IsSuccess)
        {
            _audit.Add(audit.Value!);
        }

        await _outbox.AddAsync("Customer", customer.Id, nameof(CustomerConsentChanged),
            new CustomerConsentChanged(_tenant.TenantId, customer.Id,
                customer.MarketingConsent, customer.ConsentSource,
                DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}

/// <summary>
/// Merge loser into survivor (maker-checker: approver from the request
/// must differ from the JWT actor; reason required; both audited — the
/// Slice 9 supervised-action pattern). Points balance + debt, open lots
/// (expiry preserved), addresses, issued coupons and udhaar move to the
/// survivor; the loser is MERGED with a pointer, so history refs resolve.
/// Points are never lost and debt is never forgiven silently.
/// </summary>
public sealed record MergeCustomerCommand(Guid LoserCustomerId, Guid ActorId,
    MergeCustomerRequest Request) : ICommand<CustomerResponse>;

public sealed class MergeCustomerCommandValidator : AbstractValidator<MergeCustomerCommand>
{
    public MergeCustomerCommandValidator()
    {
        RuleFor(x => x.LoserCustomerId).NotEmpty();
        RuleFor(x => x.Request.SurvivorCustomerId).NotEmpty();
        RuleFor(x => x.Request.ApproverId).NotEmpty();
        RuleFor(x => x.Request.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class MergeCustomerCommandHandler
    : IRequestHandler<MergeCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ILoyaltyPointsLotRepository _lots;
    private readonly ICustomerAddressRepository _addresses;
    private readonly ICouponRepository _coupons;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly ICustomerCreditTransactionRepository _creditTxns;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MergeCustomerCommandHandler(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, ILoyaltyTransactionRepository transactions,
        ILoyaltyPointsLotRepository lots, ICustomerAddressRepository addresses,
        ICouponRepository coupons, ICustomerCreditAccountRepository creditAccounts,
        ICustomerCreditTransactionRepository creditTxns,
        ICustomerAuditLogRepository audit, LoyaltyPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers;
        _accounts = accounts;
        _transactions = transactions;
        _lots = lots;
        _addresses = addresses;
        _coupons = coupons;
        _creditAccounts = creditAccounts;
        _creditTxns = creditTxns;
        _audit = audit;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CustomerResponse>> Handle(MergeCustomerCommand cmd,
        CancellationToken ct)
    {
        if (cmd.Request.ApproverId == cmd.ActorId)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                "Merge is maker-checker: approver must differ from the actor."));
        }

        var loser = await _customers.GetByIdAsync(cmd.LoserCustomerId, ct);
        if (loser is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer (loser)"));
        }

        var survivor = await _customers.GetByIdAsync(cmd.Request.SurvivorCustomerId, ct);
        if (survivor is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer (survivor)"));
        }

        if (survivor.Status != Domain.Customer.Active)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                "Survivor must be ACTIVE."));
        }

        // Validate the loser transition before mutating anything.
        if (loser.Status is Domain.Customer.Merged or Domain.Customer.Erased)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                $"A {loser.Status} customer cannot be merged."));
        }

        if (loser.Id == survivor.Id)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                "A customer cannot merge into itself."));
        }

        var pointsMoved = 0;
        var loserAccount = await _accounts.GetByCustomerIdAsync(loser.Id, ct);
        if (loserAccount is not null
            && (loserAccount.PointsBalance > 0 || loserAccount.PointsDebt > 0))
        {
            var survivorAccountResult = await _posting.EnsureAccountAsync(survivor, ct);
            if (survivorAccountResult.IsFailure)
            {
                return Result<CustomerResponse>.Failure(survivorAccountResult.Error!);
            }

            var survivorAccount = survivorAccountResult.Value!;
            var (balance, debt) = loserAccount.ZeroForMerge();
            pointsMoved = balance;
            survivorAccount.AbsorbMerge(balance, debt);

            var key = $"merge:{loser.Id}:{survivor.Id}";
            AddMergeTxn(loserAccount, -balance, LoyaltyTransaction.MergeOut,
                $"{key}:out", cmd.Request.Reason, survivor.Id);
            AddMergeTxn(survivorAccount, balance, LoyaltyTransaction.MergeIn,
                $"{key}:in",
                debt > 0 ? $"{cmd.Request.Reason} Debt {debt} transferred." : cmd.Request.Reason,
                loser.Id);

            foreach (var lot in await _lots.ListOpenByAccountAsync(loserAccount.Id, ct))
            {
                lot.ReassignTo(survivorAccount.Id);
            }
        }

        // Addresses follow; survivor's existing default wins.
        var survivorAddresses = await RepoPaging.ListAllAsync(_addresses,
            a => a.CustomerId == survivor.Id, ct);
        var survivorHasDefault = survivorAddresses.Any(a => a.IsDefault);
        foreach (var address in await RepoPaging.ListAllAsync(_addresses,
                     a => a.CustomerId == loser.Id, ct))
        {
            address.ReassignTo(survivor.Id, keepDefault: !survivorHasDefault);
            if (address.IsDefault)
            {
                survivorHasDefault = true;
            }
        }

        foreach (var coupon in await RepoPaging.ListAllAsync(_coupons,
                     c => c.CustomerId == loser.Id && c.Status == Coupon.Issued, ct))
        {
            coupon.ReassignTo(survivor.Id);
        }

        // Udhaar follows the person.
        var loserCredit = await _creditAccounts.GetByCustomerIdAsync(loser.Id, ct);
        if (loserCredit is not null)
        {
            var survivorCredit = await _creditAccounts.GetByCustomerIdAsync(survivor.Id, ct);
            if (survivorCredit is null)
            {
                loserCredit.ReassignTo(survivor.Id);
                foreach (var txn in await RepoPaging.ListAllAsync(_creditTxns,
                             t => t.CreditAccountId == loserCredit.Id, ct))
                {
                    txn.ReassignTo(loserCredit.Id, survivor.Id);
                }
            }
            else
            {
                var moved = loserCredit.ZeroForMerge();
                survivorCredit.AbsorbMerge(moved);
                foreach (var txn in await RepoPaging.ListAllAsync(_creditTxns,
                             t => t.CreditAccountId == loserCredit.Id
                                  && t.RemainingAmount > 0, ct))
                {
                    txn.ReassignTo(survivorCredit.Id, survivor.Id);
                }
            }
        }

        // Same person: adopt consent/purchase history the survivor lacks.
        if (survivor.ConsentUpdatedAt is null && loser.MarketingConsent)
        {
            survivor.SetConsent(true, loser.ConsentSource ?? "MERGE",
                loser.PreferredChannel, loser.PreferredLanguage);
        }

        if (loser.LastPurchaseAt.HasValue)
        {
            survivor.RecordPurchase(loser.LastPurchaseAt.Value);
        }

        var marked = loser.MarkMergedInto(survivor.Id);
        if (marked.IsFailure)
        {
            return Result<CustomerResponse>.Failure(marked.Error!);
        }

        var audit = CustomerAuditLog.Create(loser.Id, CustomerAuditLog.Merge,
            cmd.ActorId, cmd.Request.ApproverId, cmd.Request.Reason,
            $"survivor={survivor.Id} pointsMoved={pointsMoved}");
        if (audit.IsSuccess)
        {
            _audit.Add(audit.Value!);
        }

        await _outbox.AddAsync("Customer", loser.Id, nameof(CustomerMerged),
            new CustomerMerged(_tenant.TenantId, loser.Id, survivor.Id, pointsMoved,
                DateTimeOffset.UtcNow), ct);
        // Slice 10 Part B: survivor till snapshot so device packs show
        // the combined points/udhaar immediately (loser tombstone rides
        // CustomerMerged).
        var packAccount = await _accounts.GetByCustomerIdAsync(survivor.Id, ct);
        var packCredit = await _creditAccounts.GetByCustomerIdAsync(survivor.Id, ct);
        await _outbox.AddAsync("Customer", survivor.Id,
            nameof(CustomerTillSnapshotChanged),
            TillSnapshot.For(_tenant.TenantId, survivor, packAccount,
                packCredit), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(survivor));
    }

    private void AddMergeTxn(LoyaltyAccount account, int delta, string type,
        string idempotencyKey, string reason, Guid referenceId)
    {
        var txn = LoyaltyTransaction.Create(account.Id, null, delta, type,
            account.PointsBalance, idempotencyKey, reason, "MERGE", referenceId);
        if (txn.IsSuccess)
        {
            _transactions.Add(txn.Value!);
        }
    }
}

/// <summary>
/// Privacy erase (maker-checker + reason, audited): PII anonymised, phone
/// tombstoned for re-register, addresses deleted, issued coupons voided,
/// points forfeited through an EXPIRE ledger row. Refused while udhaar is
/// outstanding — settle first, so erase never writes off a receivable.
/// Loyalty/credit ledger rows stay, de-identified.
/// </summary>
public sealed record EraseCustomerCommand(Guid CustomerId, Guid ActorId,
    EraseCustomerRequest Request) : ICommand<CustomerResponse>;

public sealed class EraseCustomerCommandValidator : AbstractValidator<EraseCustomerCommand>
{
    public EraseCustomerCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Request.ApproverId).NotEmpty();
        RuleFor(x => x.Request.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class EraseCustomerCommandHandler
    : IRequestHandler<EraseCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICustomerAddressRepository _addresses;
    private readonly ICouponRepository _coupons;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public EraseCustomerCommandHandler(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, ICustomerAddressRepository addresses,
        ICouponRepository coupons, ICustomerCreditAccountRepository creditAccounts,
        ICustomerAuditLogRepository audit, LoyaltyPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers;
        _accounts = accounts;
        _addresses = addresses;
        _coupons = coupons;
        _creditAccounts = creditAccounts;
        _audit = audit;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CustomerResponse>> Handle(EraseCustomerCommand cmd,
        CancellationToken ct)
    {
        if (cmd.Request.ApproverId == cmd.ActorId)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                "Erase is maker-checker: approver must differ from the actor."));
        }

        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        if (customer.Status is Domain.Customer.Merged or Domain.Customer.Erased)
        {
            return Result<CustomerResponse>.Failure(Errors.Validation(
                $"A {customer.Status} customer cannot be erased here."));
        }

        var credit = await _creditAccounts.GetByCustomerIdAsync(customer.Id, ct);
        if (credit is not null && credit.BalanceDue > 0)
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Udhaar balance {credit.BalanceDue} is outstanding; settle before erase."));
        }

        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        if (account is not null && account.PointsBalance > 0)
        {
            var expired = await _posting.ExpireAsync(customer, account,
                account.PointsBalance, null, $"erase:{customer.Id}",
                "Points forfeited on privacy erase", ct);
            if (expired.IsFailure)
            {
                return Result<CustomerResponse>.Failure(expired.Error!);
            }
        }

        foreach (var address in await RepoPaging.ListAllAsync(_addresses,
                     a => a.CustomerId == customer.Id, ct))
        {
            _addresses.Remove(address);
        }

        foreach (var coupon in await RepoPaging.ListAllAsync(_coupons,
                     c => c.CustomerId == customer.Id && c.Status == Coupon.Issued, ct))
        {
            coupon.VoidCoupon();
        }

        var erased = customer.Erase();
        if (erased.IsFailure)
        {
            return Result<CustomerResponse>.Failure(erased.Error!);
        }

        var audit = CustomerAuditLog.Create(customer.Id, CustomerAuditLog.Erase,
            cmd.ActorId, cmd.Request.ApproverId, cmd.Request.Reason, null);
        if (audit.IsSuccess)
        {
            _audit.Add(audit.Value!);
        }

        await _outbox.AddAsync("Customer", customer.Id, nameof(CustomerErased),
            new CustomerErased(_tenant.TenantId, customer.Id, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}

using Anaya.Customer.Application.Commands.Campaigns;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.Slice10;

// Slice 10 Part A queries: phone lookup, dedupe report, privacy export,
// liability, segment preview, coupon validation, udhaar ageing.

/// <summary>Till lookup by phone (any format): normalises, then returns the
/// live customer — a merged loser resolves to its survivor. Unknown number
/// is 404 (fail-closed; quick-create is the explicit next step).</summary>
public sealed record LookupCustomerByPhoneQuery(string Phone) : IQuery<CustomerResponse>;

public sealed class LookupCustomerByPhoneQueryHandler
    : IRequestHandler<LookupCustomerByPhoneQuery, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly LoyaltyPostingService _posting;
    private readonly CustomerIdentityOptions _identity;

    public LookupCustomerByPhoneQueryHandler(ICustomerRepository customers,
        LoyaltyPostingService posting, CustomerIdentityOptions identity)
    {
        _customers = customers;
        _posting = posting;
        _identity = identity;
    }

    public async Task<Result<CustomerResponse>> Handle(LookupCustomerByPhoneQuery query,
        CancellationToken ct)
    {
        var normalised = PhoneNumber.Normalize(query.Phone,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Result<CustomerResponse>.Failure(normalised.Error!);
        }

        var customer = await _customers.GetByPhoneAsync(normalised.Value!, ct);
        if (customer is null)
        {
            return Result<CustomerResponse>.Failure(Errors.NotFound("Customer"));
        }

        var resolved = await _posting.ResolveCustomerAsync(customer.Id, ct);
        return Result<CustomerResponse>.Success(
            CustomerResponse.From(resolved ?? customer));
    }
}

/// <summary>
/// Dedupe report: live customers sharing a normalised phone (legacy rows
/// from before the unique index — run this before creating the index on an
/// existing database), plus missing/invalid-phone rows. Nothing is
/// auto-merged; merge is the explicit maker-checker command.
/// </summary>
public sealed record DedupeReportQuery : IQuery<DedupeReportResponse>;

public sealed class DedupeReportQueryHandler
    : IRequestHandler<DedupeReportQuery, Result<DedupeReportResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly CustomerIdentityOptions _identity;

    public DedupeReportQueryHandler(ICustomerRepository customers,
        CustomerIdentityOptions identity)
    {
        _customers = customers;
        _identity = identity;
    }

    public async Task<Result<DedupeReportResponse>> Handle(DedupeReportQuery query,
        CancellationToken ct)
    {
        var all = await RepoPaging.ListAllAsync(_customers, null, ct);
        var live = all.Where(c => c.Status is Domain.Customer.Active
            or Domain.Customer.Inactive).ToList();

        var groups = new List<DedupeGroupResponse>();
        var byPhone = new Dictionary<string, List<Domain.Customer>>();
        var missing = new List<Domain.Customer>();
        var invalid = new List<Domain.Customer>();
        foreach (var customer in live)
        {
            if (string.IsNullOrWhiteSpace(customer.Phone))
            {
                missing.Add(customer);
                continue;
            }

            var normalised = PhoneNumber.Normalize(customer.Phone,
                _identity.DefaultCountryCode, _identity.NationalNumberLength);
            if (normalised.IsFailure)
            {
                invalid.Add(customer);
                continue;
            }

            if (!byPhone.TryGetValue(normalised.Value!, out var list))
            {
                list = new List<Domain.Customer>();
                byPhone[normalised.Value!] = list;
            }

            list.Add(customer);
        }

        foreach (var (phone, customers) in byPhone.Where(kv => kv.Value.Count > 1)
                     .OrderBy(kv => kv.Key))
        {
            groups.Add(new DedupeGroupResponse(PhoneNumber.Mask(phone),
                "DUPLICATE_PHONE", customers.Select(CustomerResponse.From).ToList()));
        }

        if (missing.Count > 0)
        {
            groups.Add(new DedupeGroupResponse(null, "MISSING_PHONE",
                missing.Select(CustomerResponse.From).ToList()));
        }

        if (invalid.Count > 0)
        {
            groups.Add(new DedupeGroupResponse(null, "INVALID_PHONE",
                invalid.Select(CustomerResponse.From).ToList()));
        }

        return Result<DedupeReportResponse>.Success(
            new DedupeReportResponse(groups, live.Count));
    }
}

/// <summary>Privacy export (audited): customer + addresses + loyalty +
/// udhaar + coupons as one JSON document.</summary>
public sealed record ExportCustomerQuery(Guid CustomerId, Guid ActorId)
    : IQuery<CustomerExportResponse>;

public sealed class ExportCustomerQueryHandler
    : IRequestHandler<ExportCustomerQuery, Result<CustomerExportResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ICustomerAddressRepository _addresses;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly ICustomerCreditTransactionRepository _creditTxns;
    private readonly ICouponRepository _coupons;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly IUnitOfWork _uow;

    public ExportCustomerQueryHandler(ICustomerRepository customers,
        ICustomerAddressRepository addresses, ILoyaltyAccountRepository accounts,
        ILoyaltyTransactionRepository transactions,
        ICustomerCreditAccountRepository creditAccounts,
        ICustomerCreditTransactionRepository creditTxns, ICouponRepository coupons,
        ICustomerAuditLogRepository audit, IUnitOfWork uow)
    {
        _customers = customers;
        _addresses = addresses;
        _accounts = accounts;
        _transactions = transactions;
        _creditAccounts = creditAccounts;
        _creditTxns = creditTxns;
        _coupons = coupons;
        _audit = audit;
        _uow = uow;
    }

    public async Task<Result<CustomerExportResponse>> Handle(ExportCustomerQuery query,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(query.CustomerId, ct);
        if (customer is null)
        {
            return Result<CustomerExportResponse>.Failure(Errors.NotFound("Customer"));
        }

        var addresses = await RepoPaging.ListAllAsync(_addresses,
            a => a.CustomerId == customer.Id, ct);
        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        var txns = account is null
            ? new List<LoyaltyTransaction>()
            : await RepoPaging.ListAllAsync(_transactions,
                t => t.LoyaltyAccountId == account.Id, ct);
        var credit = await _creditAccounts.GetByCustomerIdAsync(customer.Id, ct);
        var creditTxns = await RepoPaging.ListAllAsync(_creditTxns,
            t => t.CustomerId == customer.Id, ct);
        var coupons = await RepoPaging.ListAllAsync(_coupons,
            c => c.CustomerId == customer.Id, ct);

        var audit = CustomerAuditLog.Create(customer.Id, CustomerAuditLog.Export,
            query.ActorId, null, null, null);
        if (audit.IsSuccess)
        {
            _audit.Add(audit.Value!);
            await _uow.SaveChangesAsync(ct);
        }

        return Result<CustomerExportResponse>.Success(new CustomerExportResponse(
            CustomerResponse.From(customer),
            addresses.Select(CustomerAddressResponse.From).ToList(),
            account is null ? null : LoyaltyAccountResponse.From(account),
            txns.Select(LoyaltyTransactionResponse.From).ToList(),
            credit is null ? null : CreditAccountResponse.From(credit),
            creditTxns.Select(CreditTransactionResponse.From).ToList(),
            coupons.Select(CouponResponse.From).ToList(),
            DateTimeOffset.UtcNow));
    }
}

public sealed record LoyaltyLiabilityQuery : IQuery<LoyaltyLiabilityResponse>;

public sealed class LoyaltyLiabilityQueryHandler
    : IRequestHandler<LoyaltyLiabilityQuery, Result<LoyaltyLiabilityResponse>>
{
    private readonly LoyaltyPostingService _posting;

    public LoyaltyLiabilityQueryHandler(LoyaltyPostingService posting)
    {
        _posting = posting;
    }

    public async Task<Result<LoyaltyLiabilityResponse>> Handle(
        LoyaltyLiabilityQuery query, CancellationToken ct)
        => Result<LoyaltyLiabilityResponse>.Success(await _posting.LiabilityAsync(ct));
}

public sealed record SegmentMembersQuery(Guid SegmentId)
    : IQuery<SegmentMembersResponse>;

public sealed class SegmentMembersQueryHandler
    : IRequestHandler<SegmentMembersQuery, Result<SegmentMembersResponse>>
{
    private readonly ICustomerSegmentRepository _segments;
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;

    public SegmentMembersQueryHandler(ICustomerSegmentRepository segments,
        ICustomerRepository customers, ILoyaltyAccountRepository accounts)
    {
        _segments = segments;
        _customers = customers;
        _accounts = accounts;
    }

    public async Task<Result<SegmentMembersResponse>> Handle(SegmentMembersQuery query,
        CancellationToken ct)
    {
        var segment = await _segments.GetByIdAsync(query.SegmentId, ct);
        if (segment is null)
        {
            return Result<SegmentMembersResponse>.Failure(
                Errors.NotFound("CustomerSegment"));
        }

        var members = await SegmentEvaluation.MembersAsync(segment, _customers,
            _accounts, ct);
        return Result<SegmentMembersResponse>.Success(new SegmentMembersResponse(
            segment.Id, members.Count,
            members.Take(100).Select(CustomerResponse.From).ToList()));
    }
}

/// <summary>Till coupon validation: no mutation, valid/invalid + discount
/// or the reason. Unknown code is invalid, not an exception.</summary>
public sealed record ValidateCouponQuery(CouponUseRequest Request)
    : IQuery<CouponValidationResponse>;

public sealed class ValidateCouponQueryHandler
    : IRequestHandler<ValidateCouponQuery, Result<CouponValidationResponse>>
{
    private readonly ICouponRepository _coupons;
    private readonly LoyaltyPostingService _posting;

    public ValidateCouponQueryHandler(ICouponRepository coupons,
        LoyaltyPostingService posting)
    {
        _coupons = coupons;
        _posting = posting;
    }

    public async Task<Result<CouponValidationResponse>> Handle(ValidateCouponQuery query,
        CancellationToken ct)
    {
        var code = query.Request.Code.Trim().ToUpperInvariant();
        var coupon = await _coupons.GetByCodeAsync(code, ct);
        if (coupon is null)
        {
            return Result<CouponValidationResponse>.Success(
                new CouponValidationResponse(code, false, 0m, Guid.Empty,
                    "Coupon not found."));
        }

        Guid? ownerId = query.Request.CustomerId;
        if (ownerId.HasValue)
        {
            var customer = await _posting.ResolveCustomerAsync(ownerId.Value, ct);
            if (customer is null || customer.Status != Domain.Customer.Active)
            {
                return Result<CouponValidationResponse>.Success(
                    new CouponValidationResponse(code, false, 0m, coupon.CustomerId,
                        "Customer unknown or not ACTIVE."));
            }

            ownerId = customer.Id;
        }

        var valid = coupon.ValidateFor(query.Request.BillAmount, ownerId,
            DateTimeOffset.UtcNow);
        return Result<CouponValidationResponse>.Success(valid.IsSuccess
            ? new CouponValidationResponse(code, true, valid.Value, coupon.CustomerId, null)
            : new CouponValidationResponse(code, false, 0m, coupon.CustomerId,
                valid.Error!.Message));
    }
}

public sealed record CreditAccountQuery(Guid CustomerId) : IQuery<CreditAccountResponse>;

public sealed class CreditAccountQueryHandler
    : IRequestHandler<CreditAccountQuery, Result<CreditAccountResponse>>
{
    private readonly ICustomerCreditAccountRepository _accounts;
    private readonly LoyaltyPostingService _posting;

    public CreditAccountQueryHandler(ICustomerCreditAccountRepository accounts,
        LoyaltyPostingService posting)
    {
        _accounts = accounts;
        _posting = posting;
    }

    public async Task<Result<CreditAccountResponse>> Handle(CreditAccountQuery query,
        CancellationToken ct)
    {
        var customer = await _posting.ResolveCustomerAsync(query.CustomerId, ct);
        if (customer is null)
        {
            return Result<CreditAccountResponse>.Failure(Errors.NotFound("Customer"));
        }

        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        return account is null
            ? Result<CreditAccountResponse>.Failure(
                Errors.NotFound("CustomerCreditAccount"))
            : Result<CreditAccountResponse>.Success(CreditAccountResponse.From(account));
    }
}

/// <summary>Udhaar ageing: open debits bucketed by days overdue.</summary>
public sealed record CreditAgeingQuery(Guid CustomerId) : IQuery<CreditAgeingResponse>;

public sealed class CreditAgeingQueryHandler
    : IRequestHandler<CreditAgeingQuery, Result<CreditAgeingResponse>>
{
    private readonly ICustomerCreditAccountRepository _accounts;
    private readonly ICustomerCreditTransactionRepository _txns;
    private readonly LoyaltyPostingService _posting;

    public CreditAgeingQueryHandler(ICustomerCreditAccountRepository accounts,
        ICustomerCreditTransactionRepository txns, LoyaltyPostingService posting)
    {
        _accounts = accounts;
        _txns = txns;
        _posting = posting;
    }

    public async Task<Result<CreditAgeingResponse>> Handle(CreditAgeingQuery query,
        CancellationToken ct)
    {
        var customer = await _posting.ResolveCustomerAsync(query.CustomerId, ct);
        if (customer is null)
        {
            return Result<CreditAgeingResponse>.Failure(Errors.NotFound("Customer"));
        }

        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        if (account is null)
        {
            return Result<CreditAgeingResponse>.Failure(
                Errors.NotFound("CustomerCreditAccount"));
        }

        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        decimal notDue = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0;
        foreach (var debit in await RepoPaging.ListAllAsync(_txns,
                     t => t.CreditAccountId == account.Id && t.RemainingAmount > 0, ct))
        {
            var overdueDays = debit.DueDate.HasValue
                ? today.DayNumber - debit.DueDate.Value.DayNumber
                : 0;
            switch (overdueDays)
            {
                case <= 0: notDue += debit.RemainingAmount; break;
                case <= 30: b1 += debit.RemainingAmount; break;
                case <= 60: b2 += debit.RemainingAmount; break;
                case <= 90: b3 += debit.RemainingAmount; break;
                default: b4 += debit.RemainingAmount; break;
            }
        }

        return Result<CreditAgeingResponse>.Success(new CreditAgeingResponse(
            customer.Id, account.BalanceDue, notDue, b1, b2, b3, b4, today));
    }
}

// ---- Slice 10 Part B: till summary + campaign/coupon lists (S-E11.5) ----

/// <summary>Till summary by customer id (merged loser resolves to
/// survivor): identity + points/tier/point-value + udhaar + consent in
/// one call for the till picker. Unknown customer is 404 fail-closed.</summary>
public sealed record CustomerTillSummaryQuery(Guid CustomerId)
    : IQuery<CustomerTillSummaryResponse>;

public sealed class CustomerTillSummaryQueryHandler
    : IRequestHandler<CustomerTillSummaryQuery,
        Result<CustomerTillSummaryResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly LoyaltyPostingService _posting;
    private readonly LoyaltyOptions _options;

    public CustomerTillSummaryQueryHandler(ILoyaltyAccountRepository accounts,
        ICustomerCreditAccountRepository creditAccounts,
        LoyaltyPostingService posting, LoyaltyOptions options)
    {
        _accounts = accounts; _creditAccounts = creditAccounts;
        _posting = posting; _options = options;
    }

    public async Task<Result<CustomerTillSummaryResponse>> Handle(
        CustomerTillSummaryQuery query, CancellationToken ct)
    {
        var customer = await _posting.ResolveCustomerAsync(query.CustomerId, ct);
        if (customer is null)
            return Result<CustomerTillSummaryResponse>.Failure(
                Errors.NotFound("Customer"));
        var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        var credit = await _creditAccounts.GetByCustomerIdAsync(customer.Id, ct);
        return Result<CustomerTillSummaryResponse>.Success(
            new CustomerTillSummaryResponse(CustomerResponse.From(customer),
                account is null ? null : LoyaltyAccountResponse.From(account),
                _options.PointValueRupees,
                credit is null ? null : CreditAccountResponse.From(credit)));
    }
}

/// <summary>Till summary by phone (any format) — the picker's one call:
/// lookup + points + udhaar. Unknown number 404 (quick-create next).</summary>
public sealed record CustomerTillSummaryByPhoneQuery(string Phone)
    : IQuery<CustomerTillSummaryResponse>;

public sealed class CustomerTillSummaryByPhoneQueryHandler
    : IRequestHandler<CustomerTillSummaryByPhoneQuery,
        Result<CustomerTillSummaryResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly CustomerTillSummaryQueryHandler _summary;
    private readonly CustomerIdentityOptions _identity;

    public CustomerTillSummaryByPhoneQueryHandler(
        ICustomerRepository customers, ILoyaltyAccountRepository accounts,
        ICustomerCreditAccountRepository creditAccounts,
        LoyaltyPostingService posting, LoyaltyOptions options,
        CustomerIdentityOptions identity)
    {
        _customers = customers;
        _summary = new CustomerTillSummaryQueryHandler(accounts,
            creditAccounts, posting, options);
        _identity = identity;
    }

    public async Task<Result<CustomerTillSummaryResponse>> Handle(
        CustomerTillSummaryByPhoneQuery query, CancellationToken ct)
    {
        var normalised = Domain.PhoneNumber.Normalize(query.Phone,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (normalised.IsFailure)
            return Result<CustomerTillSummaryResponse>.Failure(
                normalised.Error!);
        var customer = await _customers.GetByPhoneAsync(normalised.Value!, ct);
        if (customer is null)
            return Result<CustomerTillSummaryResponse>.Failure(
                Errors.NotFound("Customer"));
        return await _summary.Handle(
            new CustomerTillSummaryQuery(customer.Id), ct);
    }
}

public sealed record ListSegmentsQuery(PaginationParams Page)
    : IQuery<PagedResult<SegmentResponse>>;

public sealed class ListSegmentsQueryHandler
    : IRequestHandler<ListSegmentsQuery, Result<PagedResult<SegmentResponse>>>
{
    private readonly ICustomerSegmentRepository _segments;
    public ListSegmentsQueryHandler(ICustomerSegmentRepository segments) =>
        _segments = segments;

    public async Task<Result<PagedResult<SegmentResponse>>> Handle(
        ListSegmentsQuery query, CancellationToken ct)
    {
        var page = await _segments.ListAsync(null, query.Page, ct);
        return Result<PagedResult<SegmentResponse>>.Success(
            new PagedResult<SegmentResponse>(
                page.Items.Select(SegmentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListCampaignsQuery(PaginationParams Page,
    string? Status = null) : IQuery<PagedResult<CampaignResponse>>;

public sealed class ListCampaignsQueryHandler
    : IRequestHandler<ListCampaignsQuery, Result<PagedResult<CampaignResponse>>>
{
    private readonly ICampaignRepository _campaigns;
    public ListCampaignsQueryHandler(ICampaignRepository campaigns) =>
        _campaigns = campaigns;

    public async Task<Result<PagedResult<CampaignResponse>>> Handle(
        ListCampaignsQuery query, CancellationToken ct)
    {
        var status = string.IsNullOrWhiteSpace(query.Status)
            ? null : query.Status.Trim().ToUpperInvariant();
        var page = await _campaigns.ListAsync(
            c => status == null || c.Status == status, query.Page, ct);
        return Result<PagedResult<CampaignResponse>>.Success(
            new PagedResult<CampaignResponse>(
                page.Items.Select(CampaignResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListCouponsQuery(PaginationParams Page,
    Guid? CustomerId = null, Guid? CampaignId = null, string? Status = null)
    : IQuery<PagedResult<CouponResponse>>;

public sealed class ListCouponsQueryHandler
    : IRequestHandler<ListCouponsQuery, Result<PagedResult<CouponResponse>>>
{
    private readonly ICouponRepository _coupons;
    public ListCouponsQueryHandler(ICouponRepository coupons) =>
        _coupons = coupons;

    public async Task<Result<PagedResult<CouponResponse>>> Handle(
        ListCouponsQuery query, CancellationToken ct)
    {
        var status = string.IsNullOrWhiteSpace(query.Status)
            ? null : query.Status.Trim().ToUpperInvariant();
        var page = await _coupons.ListAsync(c =>
            (query.CustomerId == null || c.CustomerId == query.CustomerId)
            && (query.CampaignId == null || c.CampaignId == query.CampaignId)
            && (status == null || c.Status == status), query.Page, ct);
        return Result<PagedResult<CouponResponse>>.Success(
            new PagedResult<CouponResponse>(
                page.Items.Select(CouponResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

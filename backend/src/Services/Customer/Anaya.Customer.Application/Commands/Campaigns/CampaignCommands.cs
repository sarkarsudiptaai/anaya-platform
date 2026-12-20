using System.Security.Cryptography;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Campaigns;

// Slice 10 Part A (S-E13.4): segments, campaigns, coupon issuance and
// till redemption. No notification is sent (placeholder intent only);
// gift cards deferred to Finance (Slice 12) — no structure exists yet.

public sealed record CreateSegmentCommand(CreateSegmentRequest Request)
    : ICommand<SegmentResponse>;

public sealed class CreateSegmentCommandValidator : AbstractValidator<CreateSegmentCommand>
{
    public CreateSegmentCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(120);
    }
}

public sealed class CreateSegmentCommandHandler
    : IRequestHandler<CreateSegmentCommand, Result<SegmentResponse>>
{
    private readonly ICustomerSegmentRepository _segments;
    private readonly IUnitOfWork _uow;

    public CreateSegmentCommandHandler(ICustomerSegmentRepository segments, IUnitOfWork uow)
    {
        _segments = segments;
        _uow = uow;
    }

    public async Task<Result<SegmentResponse>> Handle(CreateSegmentCommand cmd,
        CancellationToken ct)
    {
        var r = cmd.Request;
        var created = CustomerSegment.Create(r.Name, r.Tier, r.MinPoints, r.MaxPoints,
            r.LastPurchaseWithinDays, r.NoPurchaseForDays, r.RequireMarketingConsent);
        if (created.IsFailure)
        {
            return Result<SegmentResponse>.Failure(created.Error!);
        }

        _segments.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SegmentResponse>.Success(SegmentResponse.From(created.Value!));
    }
}

public sealed record CreateCampaignCommand(CreateCampaignRequest Request)
    : ICommand<CampaignResponse>;

public sealed class CreateCampaignCommandValidator : AbstractValidator<CreateCampaignCommand>
{
    public CreateCampaignCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Request.SegmentId).NotEmpty();
        RuleFor(x => x.Request.CouponValue).GreaterThan(0);
        RuleFor(x => x.Request.CouponValidityDays).GreaterThan(0);
    }
}

public sealed class CreateCampaignCommandHandler
    : IRequestHandler<CreateCampaignCommand, Result<CampaignResponse>>
{
    private readonly ICampaignRepository _campaigns;
    private readonly ICustomerSegmentRepository _segments;
    private readonly IUnitOfWork _uow;

    public CreateCampaignCommandHandler(ICampaignRepository campaigns,
        ICustomerSegmentRepository segments, IUnitOfWork uow)
    {
        _campaigns = campaigns;
        _segments = segments;
        _uow = uow;
    }

    public async Task<Result<CampaignResponse>> Handle(CreateCampaignCommand cmd,
        CancellationToken ct)
    {
        if (await _segments.GetByIdAsync(cmd.Request.SegmentId, ct) is null)
        {
            return Result<CampaignResponse>.Failure(Errors.NotFound("CustomerSegment"));
        }

        var r = cmd.Request;
        var created = Campaign.Create(r.Name, r.SegmentId, r.CouponValueType,
            r.CouponValue, r.MinBillAmount, r.MaxDiscount, r.CouponValidityDays,
            r.CodePrefix);
        if (created.IsFailure)
        {
            return Result<CampaignResponse>.Failure(created.Error!);
        }

        _campaigns.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CampaignResponse>.Success(CampaignResponse.From(created.Value!));
    }
}

public sealed record ActivateCampaignCommand(Guid CampaignId) : ICommand<CampaignResponse>;
public sealed record EndCampaignCommand(Guid CampaignId) : ICommand<CampaignResponse>;

public sealed class CampaignLifecycleHandler
    : IRequestHandler<ActivateCampaignCommand, Result<CampaignResponse>>,
      IRequestHandler<EndCampaignCommand, Result<CampaignResponse>>
{
    private readonly ICampaignRepository _campaigns;
    private readonly IUnitOfWork _uow;

    public CampaignLifecycleHandler(ICampaignRepository campaigns, IUnitOfWork uow)
    {
        _campaigns = campaigns;
        _uow = uow;
    }

    public Task<Result<CampaignResponse>> Handle(ActivateCampaignCommand cmd,
        CancellationToken ct) => TransitionAsync(cmd.CampaignId, c => c.Activate(), ct);

    public Task<Result<CampaignResponse>> Handle(EndCampaignCommand cmd,
        CancellationToken ct) => TransitionAsync(cmd.CampaignId, c => c.End(), ct);

    private async Task<Result<CampaignResponse>> TransitionAsync(Guid id,
        Func<Campaign, Result> transition, CancellationToken ct)
    {
        var campaign = await _campaigns.GetByIdAsync(id, ct);
        if (campaign is null)
        {
            return Result<CampaignResponse>.Failure(Errors.NotFound("Campaign"));
        }

        var result = transition(campaign);
        if (result.IsFailure)
        {
            return Result<CampaignResponse>.Failure(result.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CampaignResponse>.Success(CampaignResponse.From(campaign));
    }
}

/// <summary>Shared segment evaluation (preview + issuance).</summary>
internal static class SegmentEvaluation
{
    public static async Task<List<Domain.Customer>> MembersAsync(
        CustomerSegment segment, ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var allCustomers = await RepoPaging.ListAllAsync(customers, null, ct);
        var allAccounts = await RepoPaging.ListAllAsync(accounts, null, ct);
        var byCustomer = allAccounts.ToDictionary(a => a.CustomerId);
        return allCustomers
            .Where(c => segment.Matches(c,
                byCustomer.TryGetValue(c.Id, out var a) ? a : null, now))
            .ToList();
    }
}

/// <summary>
/// Issues one single-use coupon per segment member (consent honoured via
/// the segment definition; already-issued members are skipped, so a
/// re-issue is safe). Codes are unique per tenant. No notification sent —
/// the campaign's placeholder intent is returned as-is.
/// </summary>
public sealed record IssueCouponsCommand(Guid CampaignId) : ICommand<IssueCouponsResponse>;

public sealed class IssueCouponsCommandHandler
    : IRequestHandler<IssueCouponsCommand, Result<IssueCouponsResponse>>
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private readonly ICampaignRepository _campaigns;
    private readonly ICustomerSegmentRepository _segments;
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICouponRepository _coupons;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public IssueCouponsCommandHandler(ICampaignRepository campaigns,
        ICustomerSegmentRepository segments, ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, ICouponRepository coupons,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _campaigns = campaigns;
        _segments = segments;
        _customers = customers;
        _accounts = accounts;
        _coupons = coupons;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<IssueCouponsResponse>> Handle(IssueCouponsCommand cmd,
        CancellationToken ct)
    {
        var campaign = await _campaigns.GetByIdAsync(cmd.CampaignId, ct);
        if (campaign is null)
        {
            return Result<IssueCouponsResponse>.Failure(Errors.NotFound("Campaign"));
        }

        if (campaign.Status != Campaign.Active)
        {
            return Result<IssueCouponsResponse>.Failure(Errors.Validation(
                $"Coupons issue only from an ACTIVE campaign (is {campaign.Status})."));
        }

        var segment = await _segments.GetByIdAsync(campaign.SegmentId, ct);
        if (segment is null)
        {
            return Result<IssueCouponsResponse>.Failure(Errors.NotFound("CustomerSegment"));
        }

        var members = await SegmentEvaluation.MembersAsync(segment, _customers,
            _accounts, ct);
        var already = (await RepoPaging.ListAllAsync(_coupons,
                c => c.CampaignId == campaign.Id, ct))
            .Select(c => c.CustomerId).ToHashSet();
        var existingCodes = (await RepoPaging.ListAllAsync(_coupons, null, ct))
            .Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;
        var issued = 0;
        var skipped = 0;
        foreach (var member in members)
        {
            if (already.Contains(member.Id))
            {
                skipped++;
                continue;
            }

            string code;
            do
            {
                code = $"{campaign.CodePrefix}-{RandomCode()}";
            }
            while (!existingCodes.Add(code));

            var coupon = Coupon.Issue(campaign.Id, member.Id, code,
                campaign.CouponValueType, campaign.CouponValue, campaign.MinBillAmount,
                campaign.MaxDiscount, now, now.AddDays(campaign.CouponValidityDays));
            if (coupon.IsFailure)
            {
                return Result<IssueCouponsResponse>.Failure(coupon.Error!);
            }

            _coupons.Add(coupon.Value!);
            issued++;
        }

        if (issued > 0)
        {
            await _outbox.AddAsync("Campaign", campaign.Id, nameof(CouponsIssued),
                new CouponsIssued(_tenant.TenantId, campaign.Id, issued,
                    DateTimeOffset.UtcNow), ct);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<IssueCouponsResponse>.Failure(Errors.Conflict(
                "Coupon issuance raced another issue; retry (already-issued are skipped)."));
        }

        return Result<IssueCouponsResponse>.Success(new IssueCouponsResponse(
            campaign.Id, issued, skipped, members.Count, campaign.NotificationIntent));
    }

    private static string RandomCode()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return new string(bytes.ToArray().Select(b => Alphabet[b % Alphabet.Length]).ToArray());
    }
}

/// <summary>
/// Till redemption: single-use, ownership-checked fail-closed (unknown or
/// mismatched customer refuses), discount computed server-side, linkage
/// (sale + discount) recorded, CouponRedeemed emitted. A voided sale
/// restores the coupon through the PosSaleVoided consumer.
/// </summary>
public sealed record RedeemCouponCommand(CouponUseRequest Request)
    : ICommand<CouponValidationResponse>;

public sealed class RedeemCouponCommandValidator : AbstractValidator<RedeemCouponCommand>
{
    public RedeemCouponCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.BillAmount).GreaterThan(0);
    }
}

public sealed class RedeemCouponCommandHandler
    : IRequestHandler<RedeemCouponCommand, Result<CouponValidationResponse>>
{
    private readonly ICouponRepository _coupons;
    private readonly ICustomerRepository _customers;
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RedeemCouponCommandHandler(ICouponRepository coupons,
        ICustomerRepository customers, LoyaltyPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _coupons = coupons;
        _customers = customers;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CouponValidationResponse>> Handle(RedeemCouponCommand cmd,
        CancellationToken ct)
    {
        var coupon = await _coupons.GetByCodeAsync(
            cmd.Request.Code.Trim().ToUpperInvariant(), ct);
        if (coupon is null)
        {
            return Result<CouponValidationResponse>.Failure(Errors.NotFound("Coupon"));
        }

        Guid? ownerId = cmd.Request.CustomerId;
        if (ownerId.HasValue)
        {
            var customer = await _posting.ResolveCustomerAsync(ownerId.Value, ct);
            if (customer is null || customer.Status != Domain.Customer.Active)
            {
                return Result<CouponValidationResponse>.Failure(Errors.Validation(
                    "Coupon redemption refused: customer unknown or not ACTIVE."));
            }

            ownerId = customer.Id;
        }

        // Slice 10 Part B completion-retry safety: already redeemed
        // against THIS sale = replay of the same redemption, not a
        // second spend. Any other sale still refuses (single-use).
        if (coupon.Status == Coupon.Redeemed
            && cmd.Request.SaleId.HasValue
            && coupon.RedeemedSaleId == cmd.Request.SaleId.Value
            && (!ownerId.HasValue || coupon.CustomerId == ownerId.Value))
        {
            return Result<CouponValidationResponse>.Success(
                new CouponValidationResponse(coupon.Code, true,
                    coupon.DiscountAmount ?? 0m, coupon.CustomerId, null));
        }

        var redeemed = coupon.Redeem(cmd.Request.BillAmount, ownerId,
            cmd.Request.SaleId, DateTimeOffset.UtcNow);
        if (redeemed.IsFailure)
        {
            return Result<CouponValidationResponse>.Failure(redeemed.Error!);
        }

        await _outbox.AddAsync("Coupon", coupon.Id, nameof(CouponRedeemed),
            new CouponRedeemed(_tenant.TenantId, coupon.Id, coupon.CampaignId,
                coupon.CustomerId, cmd.Request.SaleId, redeemed.Value,
                DateTimeOffset.UtcNow), ct);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<CouponValidationResponse>.Failure(Errors.Conflict(
                "Coupon was redeemed concurrently; single-use enforced."));
        }

        return Result<CouponValidationResponse>.Success(new CouponValidationResponse(
            coupon.Code, true, redeemed.Value, coupon.CustomerId, null));
    }
}

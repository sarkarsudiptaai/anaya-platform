using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>
/// Manual platform billing record (owner console, 2027-01-02 GTM slice).
/// The platform owner raises an invoice by hand and marks it paid when money
/// arrives (bank transfer / UPI / cash) — there is NO payment vendor here and
/// none is invented; <see cref="PaymentReference"/> is whatever reference the
/// owner recorded (UTR etc.). TenantId is the BILLED tenant, so this row is
/// deliberately NOT tenant-query-filtered (like Tenant itself): the owner
/// console reads across tenants, gated by the platform.owner permission,
/// which is not in the tenant permission catalog (see PermissionCatalog).
/// </summary>
public sealed class TenantBillingInvoice : IHasCreatedAt
{
    public const string Draft = "DRAFT";
    public const string Issued = "ISSUED";
    public const string Paid = "PAID";
    public const string Void = "VOID";

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public string PlanCode { get; private set; } = string.Empty;
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "INR";
    public string Status { get; private set; } = Draft;
    public DateTimeOffset? IssuedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public string? PaymentReference { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private TenantBillingInvoice() { }

    public static Result<TenantBillingInvoice> Create(
        Guid tenantId, string invoiceNumber, string planCode,
        DateOnly periodStart, DateOnly periodEnd, decimal amount,
        string? currency, string? notes, bool issueNow, Guid? actorId)
    {
        if (tenantId == Guid.Empty)
            return Result<TenantBillingInvoice>.Failure(Errors.Validation("TenantId is required."));
        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return Result<TenantBillingInvoice>.Failure(Errors.Validation("Invoice number is required."));
        if (string.IsNullOrWhiteSpace(planCode))
            return Result<TenantBillingInvoice>.Failure(Errors.Validation("Plan code is required."));
        if (periodEnd < periodStart)
            return Result<TenantBillingInvoice>.Failure(Errors.Validation("Period end must not be before period start."));
        if (amount < 0)
            return Result<TenantBillingInvoice>.Failure(Errors.Validation("Amount must not be negative."));

        var now = DateTimeOffset.UtcNow;
        return Result<TenantBillingInvoice>.Success(new TenantBillingInvoice
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            InvoiceNumber = invoiceNumber.Trim(),
            PlanCode = planCode.Trim().ToUpperInvariant(),
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "INR" : currency.Trim().ToUpperInvariant(),
            Status = issueNow ? Issued : Draft,
            IssuedAt = issueNow ? now : null,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = actorId,
            UpdatedBy = actorId,
            Version = 1,
        });
    }

    public Result Issue(Guid? actorId)
    {
        if (Status != Draft)
            return Result.Failure(Errors.Conflict($"Only a DRAFT invoice can be issued (current: {Status})."));
        Status = Issued;
        IssuedAt = DateTimeOffset.UtcNow;
        Touch(actorId);
        return Result.Success();
    }

    /// <summary>Manual mark-paid: records that money was received outside the
    /// platform. Never calls a payment vendor.</summary>
    public Result MarkPaid(string? paymentReference, Guid? actorId)
    {
        if (Status is Paid or Void)
            return Result.Failure(Errors.Conflict($"Invoice is already {Status}."));
        Status = Paid;
        PaidAt = DateTimeOffset.UtcNow;
        IssuedAt ??= PaidAt;
        PaymentReference = string.IsNullOrWhiteSpace(paymentReference) ? null : paymentReference.Trim();
        Touch(actorId);
        return Result.Success();
    }

    public Result VoidInvoice(Guid? actorId)
    {
        if (Status == Paid)
            return Result.Failure(Errors.Conflict("A PAID invoice cannot be voided; raise a credit note manually."));
        Status = Void;
        Touch(actorId);
        return Result.Success();
    }

    private void Touch(Guid? actorId)
    {
        UpdatedAt = DateTimeOffset.UtcNow;
        UpdatedBy = actorId;
        Version++;
    }
}

/// <summary>
/// Team invite (2027-01-02 GTM slice). Dev flow: an admin creates the invite,
/// the API returns the raw token ONCE (only its SHA-256 hash is stored), and
/// the invitee accepts by presenting the token + the invited email, which
/// creates/activates the local user with the invited roles. Email delivery
/// and Keycloak-admin user creation stay behind IInviteDeliveryAdapter,
/// NOT_CONFIGURED until a provider is frozen — the token is shared manually
/// meanwhile, never claimed as emailed.
/// </summary>
public sealed class UserInvite : IAuditable
{
    public const string Pending = "PENDING";
    public const string Accepted = "ACCEPTED";
    public const string Revoked = "REVOKED";
    public const string Expired = "EXPIRED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Email { get; private set; } = string.Empty;
    public string? FullName { get; private set; }
    /// <summary>Comma-separated role Guids granted on accept (v1; roles are
    /// validated against the tenant at create and again at accept).</summary>
    public string RoleIdsCsv { get; private set; } = string.Empty;
    public string TokenHash { get; private set; } = string.Empty;
    public string Status { get; private set; } = Pending;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public Guid? AcceptedUserId { get; private set; }
    /// <summary>Delivery honesty: NOT_CONFIGURED until an email/Keycloak
    /// adapter is frozen; MANUAL_TOKEN when shared by hand.</summary>
    public string DeliveryStatus { get; private set; } = "NOT_CONFIGURED";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private UserInvite() { }

    public IReadOnlyList<Guid> RoleIds => RoleIdsCsv
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty)
        .Where(g => g != Guid.Empty).ToList();

    public static Result<UserInvite> Create(
        Guid tenantId, string email, string? fullName,
        IReadOnlyList<Guid> roleIds, string tokenHash, int validDays, Guid? actorId)
    {
        if (tenantId == Guid.Empty)
            return Result<UserInvite>.Failure(Errors.Validation("TenantId is required."));
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return Result<UserInvite>.Failure(Errors.Validation("A valid email is required."));
        if (string.IsNullOrWhiteSpace(tokenHash))
            return Result<UserInvite>.Failure(Errors.Validation("Token hash is required."));

        var now = DateTimeOffset.UtcNow;
        return Result<UserInvite>.Success(new UserInvite
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = email.Trim().ToLowerInvariant(),
            FullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim(),
            RoleIdsCsv = string.Join(",", roleIds.Distinct()),
            TokenHash = tokenHash,
            Status = Pending,
            ExpiresAt = now.AddDays(Math.Clamp(validDays, 1, 30)),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = actorId,
            UpdatedBy = actorId,
            Version = 1,
        });
    }

    public bool IsAcceptable(DateTimeOffset now) => Status == Pending && ExpiresAt > now;

    public void MarkAccepted(Guid userId)
    {
        Status = Accepted;
        AcceptedAt = DateTimeOffset.UtcNow;
        AcceptedUserId = userId;
        UpdatedAt = AcceptedAt.Value;
        Version++;
    }

    public Result Revoke(Guid? actorId)
    {
        if (Status != Pending)
            return Result.Failure(Errors.Conflict($"Only a PENDING invite can be revoked (current: {Status})."));
        Status = Revoked;
        UpdatedAt = DateTimeOffset.UtcNow;
        UpdatedBy = actorId;
        Version++;
        return Result.Success();
    }

    public void MarkDelivery(string deliveryStatus) => DeliveryStatus = deliveryStatus;
}

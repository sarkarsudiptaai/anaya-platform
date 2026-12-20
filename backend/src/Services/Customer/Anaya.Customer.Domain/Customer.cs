using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One retail (B2C) customer. Slice 10 Part A — D-3 FROZEN by Babi
/// (2026-12-20): PHONE-FIRST identity. The normalised mobile number
/// (<see cref="Phone"/>, see <see cref="PhoneNumber"/>) is the identity key,
/// unique per tenant (partial unique index + handler guard; duplicate
/// create returns 409 with the existing id). IdentityKeyType is therefore
/// always PHONE — any other value is rejected, not stored.
///
/// Lifecycle: ACTIVE ⇄ INACTIVE; MERGED (loser of a merge, deactivated,
/// <see cref="MergedIntoCustomerId"/> points at the survivor, history refs
/// resolve through it); ERASED (privacy erase: PII anonymised, phone
/// tombstoned to null so the number can re-register, ledger rows kept
/// de-identified). MERGED/ERASED are terminal. Consent + preferences live
/// here; marketing consent defaults to false and opt-out is honoured by
/// campaign issuance.
/// </summary>
public sealed class Customer : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";
    public const string Merged = "MERGED";
    public const string Erased = "ERASED";

    /// <summary>The frozen identity key (D-3, Babi 2026-12-20).</summary>
    public const string IdentityKeyPhone = "PHONE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    /// <summary>Normalised mobile — the identity key. Null only after erase
    /// (tombstone) or on legacy pre-Slice-10 rows awaiting dedupe.</summary>
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string IdentityKeyType { get; private set; } = IdentityKeyPhone;
    public string Status { get; private set; } = Active;
    public bool MarketingConsent { get; private set; }
    public DateTimeOffset? ConsentUpdatedAt { get; private set; }
    public string? ConsentSource { get; private set; }
    public string? PreferredChannel { get; private set; }
    public string? PreferredLanguage { get; private set; }
    public Guid? MergedIntoCustomerId { get; private set; }
    public DateTimeOffset? ErasedAt { get; private set; }
    public DateTimeOffset? LastPurchaseAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Customer()
    {
    }

    private Customer(string code, string fullName, string phone, string? email)
    {
        Id = Guid.NewGuid();
        Code = code;
        FullName = fullName;
        Phone = phone;
        Email = email;
        IdentityKeyType = IdentityKeyPhone;
    }

    public static Result<Customer> Create(string code, string fullName, string? phone,
        string? email, string? identityKeyType,
        string countryCode = PhoneNumber.DefaultCountryCode,
        int nationalLength = PhoneNumber.DefaultNationalLength)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Customer>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            return Result<Customer>.Failure(Errors.Validation("FullName is required."));
        }

        var keyCheck = CheckIdentityKeyType(identityKeyType);
        if (keyCheck.IsFailure)
        {
            return Result<Customer>.Failure(keyCheck.Error!);
        }

        var normalised = PhoneNumber.Normalize(phone, countryCode, nationalLength);
        if (normalised.IsFailure)
        {
            return Result<Customer>.Failure(normalised.Error!);
        }

        if (email is not null && string.IsNullOrWhiteSpace(email))
        {
            return Result<Customer>.Failure(Errors.Validation(
                "Email must not be blank when given."));
        }

        return Result<Customer>.Success(new Customer(code.Trim(), fullName.Trim(),
            normalised.Value!, email?.Trim()));
    }

    /// <summary>
    /// Quick-create by phone (till): code is derived deterministically from
    /// the number, name defaults to a masked placeholder until captured.
    /// The handler checks the phone first — an existing customer is a 409
    /// carrying the existing id, never a silent second row.
    /// </summary>
    public static Result<Customer> QuickCreate(string? phone, string? fullName,
        bool marketingConsent, string? consentSource,
        string countryCode = PhoneNumber.DefaultCountryCode,
        int nationalLength = PhoneNumber.DefaultNationalLength)
    {
        var normalised = PhoneNumber.Normalize(phone, countryCode, nationalLength);
        if (normalised.IsFailure)
        {
            return Result<Customer>.Failure(normalised.Error!);
        }

        var name = string.IsNullOrWhiteSpace(fullName)
            ? $"Customer {PhoneNumber.Mask(normalised.Value)}"
            : fullName.Trim();
        var customer = new Customer($"CUST-{normalised.Value}", name,
            normalised.Value!, null);
        if (marketingConsent)
        {
            customer.SetConsent(true, consentSource ?? "QUICK_CREATE", null, null);
        }

        return Result<Customer>.Success(customer);
    }

    /// <summary>Full replace of the editable fields (PUT semantics). Phone
    /// stays the identity key: changing it re-normalises and the handler
    /// re-checks uniqueness.</summary>
    public Result Update(string fullName, string? phone, string? email,
        string? identityKeyType,
        string countryCode = PhoneNumber.DefaultCountryCode,
        int nationalLength = PhoneNumber.DefaultNationalLength)
    {
        if (Status is Merged or Erased)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} customer cannot be updated."));
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            return Result.Failure(Errors.Validation("FullName is required."));
        }

        var keyCheck = CheckIdentityKeyType(identityKeyType);
        if (keyCheck.IsFailure)
        {
            return keyCheck;
        }

        var normalised = PhoneNumber.Normalize(phone, countryCode, nationalLength);
        if (normalised.IsFailure)
        {
            return Result.Failure(normalised.Error!);
        }

        if (email is not null && string.IsNullOrWhiteSpace(email))
        {
            return Result.Failure(Errors.Validation(
                "Email must not be blank when given."));
        }

        FullName = fullName.Trim();
        Phone = normalised.Value;
        Email = email?.Trim();
        IdentityKeyType = IdentityKeyPhone;
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status == Active)
        {
            return Result.Failure(Errors.Validation("Customer is already ACTIVE."));
        }

        if (Status is Merged or Erased)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} customer cannot be activated."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == Inactive)
        {
            return Result.Failure(Errors.Validation("Customer is already INACTIVE."));
        }

        if (Status is Merged or Erased)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} customer cannot be deactivated."));
        }

        Status = Inactive;
        return Result.Success();
    }

    /// <summary>Records marketing consent/preferences with source + time.
    /// Opt-out (false) is honoured by campaign issuance and any future
    /// notification intent.</summary>
    public Result SetConsent(bool marketingConsent, string? source,
        string? preferredChannel, string? preferredLanguage)
    {
        if (Status is Merged or Erased)
        {
            return Result.Failure(Errors.Validation(
                $"Consent cannot change for a {Status} customer."));
        }

        MarketingConsent = marketingConsent;
        ConsentUpdatedAt = DateTimeOffset.UtcNow;
        ConsentSource = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
        if (!string.IsNullOrWhiteSpace(preferredChannel))
        {
            PreferredChannel = preferredChannel.Trim();
        }

        if (!string.IsNullOrWhiteSpace(preferredLanguage))
        {
            PreferredLanguage = preferredLanguage.Trim();
        }

        return Result.Success();
    }

    /// <summary>
    /// Merge loser → survivor (handler moves points/addresses/credit and
    /// writes the audit row): the loser is deactivated as MERGED with the
    /// survivor pointer; its phone stays on the row for history but leaves
    /// the partial unique index, so the survivor keeps the number.
    /// </summary>
    public Result MarkMergedInto(Guid survivorCustomerId)
    {
        if (survivorCustomerId == Guid.Empty || survivorCustomerId == Id)
        {
            return Result.Failure(Errors.Validation(
                "A customer cannot merge into itself."));
        }

        if (Status is Merged or Erased)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} customer cannot be merged."));
        }

        Status = Merged;
        MergedIntoCustomerId = survivorCustomerId;
        MarketingConsent = false;
        return Result.Success();
    }

    /// <summary>
    /// Privacy erase: anonymise PII, tombstone the phone (null — the number
    /// can re-register as a new customer), clear consent/preferences.
    /// Loyalty/credit ledger rows are NOT touched: financial integrity is
    /// kept, de-identified through this row.
    /// </summary>
    public Result Erase()
    {
        if (Status == Erased)
        {
            return Result.Failure(Errors.Validation("Customer is already ERASED."));
        }

        if (Status == Merged)
        {
            return Result.Failure(Errors.Validation(
                "A MERGED customer is erased through its survivor."));
        }

        FullName = "ERASED";
        Phone = null;
        Email = null;
        MarketingConsent = false;
        ConsentSource = null;
        PreferredChannel = null;
        PreferredLanguage = null;
        Status = Erased;
        ErasedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public void RecordPurchase(DateTimeOffset at)
    {
        if (LastPurchaseAt is null || at > LastPurchaseAt)
        {
            LastPurchaseAt = at;
        }
    }

    private static Result CheckIdentityKeyType(string? identityKeyType)
    {
        if (!string.IsNullOrWhiteSpace(identityKeyType)
            && !string.Equals(identityKeyType.Trim(), IdentityKeyPhone,
                StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(Errors.Validation(
                "IdentityKeyType is frozen to PHONE (D-3, phone-first identity)."));
        }

        return Result.Success();
    }
}

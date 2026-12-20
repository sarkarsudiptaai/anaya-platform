using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record CreateCustomerRequest(string Code, string FullName, string? Phone,
    string? Email, string? IdentityKeyType,
    bool MarketingConsent = false, string? ConsentSource = null);

public sealed record UpdateCustomerRequest(string FullName, string? Phone, string? Email,
    string? IdentityKeyType);

/// <summary>Slice 10 Part A: quick-create by phone (till). Name optional —
/// a masked placeholder is stored until captured.</summary>
public sealed record QuickCreateCustomerRequest(string Phone, string? FullName = null,
    bool MarketingConsent = false, string? ConsentSource = null);

public sealed record ConsentRequest(bool MarketingConsent, string? Source = null,
    string? PreferredChannel = null, string? PreferredLanguage = null);

/// <summary>Merge/erase are maker-checker: ActorId comes from the JWT,
/// ApproverId is the second person and must differ; Reason is required.
/// Both are written to the audit log.</summary>
public sealed record MergeCustomerRequest(Guid SurvivorCustomerId, Guid ApproverId,
    string Reason);

public sealed record EraseCustomerRequest(Guid ApproverId, string Reason);

public sealed record CustomerResponse(Guid Id, string Code, string FullName, string? Phone,
    string? Email, string IdentityKeyType, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    bool MarketingConsent = false, string? ConsentSource = null,
    DateTimeOffset? ConsentUpdatedAt = null, string? PreferredChannel = null,
    string? PreferredLanguage = null, Guid? MergedIntoCustomerId = null,
    DateTimeOffset? LastPurchaseAt = null)
{
    public static CustomerResponse From(Domain.Customer e) => new(e.Id, e.Code, e.FullName,
        e.Phone, e.Email, e.IdentityKeyType, e.Status, e.CreatedAt, e.UpdatedAt, e.Version,
        e.MarketingConsent, e.ConsentSource, e.ConsentUpdatedAt, e.PreferredChannel,
        e.PreferredLanguage, e.MergedIntoCustomerId, e.LastPurchaseAt);
}

/// <summary>One dedupe-report group: customers sharing a normalised phone
/// (legacy rows from before the unique index), or with missing/invalid
/// phone. Merge resolves a group; nothing is auto-merged.</summary>
public sealed record DedupeGroupResponse(string? NormalizedPhone, string Issue,
    IReadOnlyList<CustomerResponse> Customers);

public sealed record DedupeReportResponse(IReadOnlyList<DedupeGroupResponse> Groups,
    int CustomersScanned);

using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// A third-party system this platform talks to — one of the 7 external
/// integration points (payment gateway, marketplace/OMS, logistics/courier,
/// e-invoice/e-way, bank, SSO/identity, import/export). This service
/// records the system and its configuration only: external integrations
/// stay as PLACEHOLDERS (Babi's decision 2026-12-04) — no live vendor
/// call is built here, vendors are configurable, none is named or
/// invented. The code is the business key, unique per tenant, and never
/// changes after creation. Status ACTIVE/INACTIVE records whether the
/// system is in use; a system is deleted only while nothing references
/// it (no configs, no webhooks — the handler guards that, 409 otherwise).
/// </summary>
public sealed class ExternalSystem : IAuditable
{
    public const string Payment = "PAYMENT";
    public const string Marketplace = "MARKETPLACE";
    public const string Logistics = "LOGISTICS";
    public const string EInvoice = "EINVOICE";
    public const string Bank = "BANK";
    public const string Sso = "SSO";
    // Slice 14: the 7th point gets its own type (was unrepresentable).
    public const string ImportExport = "IMPORT_EXPORT";

    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string SystemType { get; private set; } = string.Empty;
    public string? BaseUrl { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ExternalSystem()
    {
    }

    private ExternalSystem(string code, string name, string systemType,
        string? baseUrl)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        SystemType = systemType;
        BaseUrl = baseUrl;
    }

    public static Result<ExternalSystem> Create(string code, string name,
        string systemType, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "Code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "Name is required."));
        }

        var resolvedType = string.IsNullOrWhiteSpace(systemType)
            ? string.Empty
            : systemType.Trim().ToUpperInvariant();
        if (resolvedType is not Payment and not Marketplace and not Logistics
            and not EInvoice and not Bank and not Sso and not ImportExport)
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "SystemType must be PAYMENT, MARKETPLACE, LOGISTICS, EINVOICE, BANK, SSO or IMPORT_EXPORT."));
        }

        var resolvedUrl = string.IsNullOrWhiteSpace(baseUrl)
            ? null
            : baseUrl.Trim();
        if (resolvedUrl is not null && !IsHttpUrl(resolvedUrl))
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "BaseUrl must be a valid absolute http(s) URL."));
        }

        return Result<ExternalSystem>.Success(new ExternalSystem(
            code.Trim(), name.Trim(), resolvedType, resolvedUrl));
    }

    /// <summary>
    /// Name and base URL are the only editable fields, in either status —
    /// a system is fixed up while INACTIVE, then reactivated.
    /// </summary>
    public Result Update(string name, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "Name is required."));
        }

        var resolvedUrl = string.IsNullOrWhiteSpace(baseUrl)
            ? null
            : baseUrl.Trim();
        if (resolvedUrl is not null && !IsHttpUrl(resolvedUrl))
        {
            return Result<ExternalSystem>.Failure(Errors.Validation(
                "BaseUrl must be a valid absolute http(s) URL."));
        }

        Name = name.Trim();
        BaseUrl = resolvedUrl;
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status != Inactive)
        {
            return Result.Failure(Errors.Validation(
                "Only an INACTIVE system can be activated."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                "Only an ACTIVE system can be deactivated."));
        }

        Status = Inactive;
        return Result.Success();
    }

    internal static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

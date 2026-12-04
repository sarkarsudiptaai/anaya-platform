using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>The legal company behind a tenant, with its tax registrations.</summary>
public sealed class Organisation : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string? LegalName { get; private set; }
    public string? Gstin { get; private set; }
    public string? Pan { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Organisation()
    {
    }

    private Organisation(Guid tenantId, string? legalName, string? gstin, string? pan)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        LegalName = legalName;
        Gstin = gstin;
        Pan = pan;
        Status = Active;
    }

    public static Result<Organisation> Create(Guid tenantId, string? legalName, string? gstin, string? pan)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Organisation>.Failure(Errors.Validation("TenantId is required."));
        }

        return Result<Organisation>.Success(new Organisation(tenantId, BlankToNull(legalName),
            BlankToNull(gstin), BlankToNull(pan)));
    }

    public Result Update(string? legalName, string? gstin, string? pan)
    {
        LegalName = BlankToNull(legalName);
        Gstin = BlankToNull(gstin);
        Pan = BlankToNull(pan);
        return Result.Success();
    }

    public void Deactivate()
    {
        Status = Inactive;
    }

    public void Activate()
    {
        Status = Active;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

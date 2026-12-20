using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One GST return filing per period (GSTR-1 or GSTR-3B). The figures are
/// as filed — this service records the filing, it does not recompute the
/// return from the ledger (no recomputation rule exists in the DDL). A
/// FILED return is a submitted compliance record and is never edited or
/// deleted. The DDL carries no slab rates or HSN codes — those come from
/// the master-data freeze (see sql/13 header, TO CONFIRM) — so none are
/// seeded or invented here.
/// </summary>
public sealed class GstFiling : IAuditable
{
    public const string Gstr1 = "GSTR1";
    public const string Gstr3B = "GSTR3B";

    public const string Draft = "DRAFT";
    public const string Filed = "FILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReturnType { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public string Status { get; private set; } = Draft;
    public DateTimeOffset? FiledAt { get; private set; }
    // Slice 12 generation: summary + validation from the ledger, ARN after
    // filing on the portal (recorded, portal itself is a placeholder).
    public string? SummaryJson { get; private set; }
    public string? ValidationErrorsJson { get; private set; }
    public string? Arn { get; private set; }
    public DateTimeOffset? GeneratedAt { get; private set; }
    public string? RegistrationGstin { get; private set; }
    public void SetGenerated(string summaryJson, string? validationErrorsJson,
        string? registrationGstin)
    {
        SummaryJson = summaryJson; ValidationErrorsJson = validationErrorsJson;
        RegistrationGstin = registrationGstin; GeneratedAt = DateTimeOffset.UtcNow;
    }
    public Result SetArn(string arn)
    {
        if (Status != Filed)
            return Result.Failure(Errors.Validation("ARN can only be recorded after filing."));
        if (string.IsNullOrWhiteSpace(arn))
            return Result.Failure(Errors.Validation("ARN is required."));
        Arn = arn.Trim();
        return Result.Success();
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private GstFiling()
    {
    }

    private GstFiling(string returnType, string period)
    {
        Id = Guid.NewGuid();
        ReturnType = returnType;
        Period = period;
    }

    public static Result<GstFiling> Create(string returnType, string period)
    {
        if (returnType is not Gstr1 and not Gstr3B)
        {
            return Result<GstFiling>.Failure(Errors.Validation(
                "ReturnType must be GSTR1 or GSTR3B."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<GstFiling>.Failure(Errors.Validation("Period is required."));
        }

        return Result<GstFiling>.Success(new GstFiling(returnType, period.Trim()));
    }

    /// <summary>Only the period is editable, and only while DRAFT.</summary>
    public Result Update(string period)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT filing can be updated."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result.Failure(Errors.Validation("Period is required."));
        }

        Period = period.Trim();
        return Result.Success();
    }

    /// <summary>Submits the filing. A filed return is never edited or deleted.</summary>
    public Result File()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT filing can be filed."));
        }

        Status = Filed;
        FiledAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}

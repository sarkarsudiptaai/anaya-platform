using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>How much one role may approve on its own for each document type.</summary>
public sealed class ApprovalLimit : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid RoleId { get; private set; }
    public string DocumentType { get; private set; } = string.Empty;
    public decimal? MaxAmount { get; private set; }
    public bool RequiresChecker { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ApprovalLimit()
    {
    }

    private ApprovalLimit(Guid tenantId, Guid roleId, string documentType, decimal? maxAmount, bool requiresChecker)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        RoleId = roleId;
        DocumentType = documentType;
        MaxAmount = maxAmount;
        RequiresChecker = requiresChecker;
    }

    public static Result<ApprovalLimit> Create(Guid tenantId, Guid roleId, string documentType,
        decimal? maxAmount, bool requiresChecker = true)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<ApprovalLimit>.Failure(Errors.Validation("TenantId is required."));
        }

        if (roleId == Guid.Empty)
        {
            return Result<ApprovalLimit>.Failure(Errors.Validation("RoleId is required."));
        }

        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<ApprovalLimit>.Failure(Errors.Validation("DocumentType is required."));
        }

        if (maxAmount is < 0)
        {
            return Result<ApprovalLimit>.Failure(Errors.Validation("MaxAmount cannot be negative."));
        }

        return Result<ApprovalLimit>.Success(new ApprovalLimit(tenantId, roleId,
            documentType.Trim(), maxAmount, requiresChecker));
    }

    public Result Update(decimal? maxAmount, bool requiresChecker)
    {
        if (maxAmount is < 0)
        {
            return Result.Failure(Errors.Validation("MaxAmount cannot be negative."));
        }

        MaxAmount = maxAmount;
        RequiresChecker = requiresChecker;
        return Result.Success();
    }
}

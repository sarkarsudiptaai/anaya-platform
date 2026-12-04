using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Reason codes used on returns, adjustments, scrap and damage, so every
/// stock change has a stated reason. A code is unique per tenant; the code and
/// category are immutable after creation (only the description can change),
/// because adjustments and quarantine records store the code as text.
/// </summary>
public sealed class ReasonCode : IAuditable
{
    public const string Return = "RETURN";
    public const string Adjustment = "ADJUSTMENT";
    public const string Scrap = "SCRAP";
    public const string Damage = "DAMAGE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ReasonCode()
    {
    }

    private ReasonCode(string code, string category, string? description)
    {
        Id = Guid.NewGuid();
        Code = code;
        Category = category;
        Description = description;
    }

    public static Result<ReasonCode> Create(string code, string category, string? description)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<ReasonCode>.Failure(Errors.Validation("Code is required."));
        }

        if (category is not (Return or Adjustment or Scrap or Damage))
        {
            return Result<ReasonCode>.Failure(Errors.Validation(
                "Category must be RETURN, ADJUSTMENT, SCRAP or DAMAGE."));
        }

        return Result<ReasonCode>.Success(new ReasonCode(code.Trim(), category, description));
    }

    public Result UpdateDescription(string? description)
    {
        Description = description;
        return Result.Success();
    }
}

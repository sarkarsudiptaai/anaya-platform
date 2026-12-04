using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>HSN code with its description and GST rate. DDL: HsnCode is globally unique (not per tenant).</summary>
public sealed class HsnMaster : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string HsnCode { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public decimal? GstRate { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private HsnMaster()
    {
    }

    private HsnMaster(string hsnCode, string? description, decimal? gstRate)
    {
        Id = Guid.NewGuid();
        HsnCode = hsnCode;
        Description = description;
        GstRate = gstRate;
    }

    public static Result<HsnMaster> Create(string hsnCode, string? description, decimal? gstRate)
    {
        if (string.IsNullOrWhiteSpace(hsnCode))
        {
            return Result<HsnMaster>.Failure(Errors.Validation("HSN code is required."));
        }

        if (gstRate is < 0)
        {
            return Result<HsnMaster>.Failure(Errors.Validation("GST rate cannot be negative."));
        }

        return Result<HsnMaster>.Success(new HsnMaster(hsnCode.Trim(),
            string.IsNullOrWhiteSpace(description) ? null : description.Trim(), gstRate));
    }
}

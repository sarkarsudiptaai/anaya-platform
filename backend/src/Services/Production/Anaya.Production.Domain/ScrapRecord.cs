using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// Material scrapped during manufacturing, with a reason code for each record.
/// Scrapped quantities never reach finished stock and never come back — a wrong
/// record is corrected by a new record, never by editing this one.
/// </summary>
public sealed class ScrapRecord : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WoId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public string ReasonCode { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ScrapRecord()
    {
    }

    private ScrapRecord(Guid woId, Guid skuId, decimal qty, string reasonCode)
    {
        Id = Guid.NewGuid();
        WoId = woId;
        SkuId = skuId;
        Qty = qty;
        ReasonCode = reasonCode;
    }

    public static Result<ScrapRecord> Create(Guid woId, Guid skuId, decimal qty, string reasonCode)
    {
        if (woId == Guid.Empty)
        {
            return Result<ScrapRecord>.Failure(Errors.Validation("WoId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<ScrapRecord>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<ScrapRecord>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return Result<ScrapRecord>.Failure(Errors.Validation("ReasonCode is required."));
        }

        return Result<ScrapRecord>.Success(new ScrapRecord(woId, skuId, qty, reasonCode.Trim()));
    }
}

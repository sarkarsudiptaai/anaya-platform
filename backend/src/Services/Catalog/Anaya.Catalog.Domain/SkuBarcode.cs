using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>
/// One barcode in the barcode register (Slice 7, S-E6.2): a SKU may carry
/// many barcodes — the primary each barcode, pack/case barcodes with a
/// base-unit multiplier, supplier aliases. The barcode is unique per
/// tenant across ALL SKUs (DB unique index + handler check): a scan must
/// resolve to exactly one SKU, never a guess. <c>QtyMultiplier</c> is in
/// base units (a case-of-12 barcode scans as 12 eaches) so stock legs
/// deduct base quantity exactly once. The legacy <c>skus.barcode</c>
/// column stays as the primary display barcode; lookup checks this
/// register first, then the legacy column (S-E2.13 behaviour preserved).
/// </summary>
public sealed class SkuBarcode : IAuditable
{
    public const string Primary = "PRIMARY";
    public const string Pack = "PACK";
    public const string Alias = "ALIAS";
    public static readonly string[] Kinds = { Primary, Pack, Alias };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public string Barcode { get; private set; } = string.Empty;
    public string Kind { get; private set; } = Primary;
    /// <summary>Base units one scan of this barcode represents (&gt; 0).</summary>
    public decimal QtyMultiplier { get; private set; } = 1m;
    /// <summary>Pack UoM code the barcode is printed for (e.g. CASE), optional.</summary>
    public string? UomCode { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private SkuBarcode() { }

    public static Result<SkuBarcode> Create(Guid skuId, string barcode,
        string kind, decimal qtyMultiplier, string? uomCode)
    {
        if (skuId == Guid.Empty)
            return Fail("SkuId is required.");
        if (string.IsNullOrWhiteSpace(barcode))
            return Fail("Barcode is required.");
        var code = barcode.Trim();
        if (code.Length > 64)
            return Fail("Barcode must be at most 64 characters.");
        var normalized = (kind ?? string.Empty).Trim().ToUpperInvariant();
        if (!Kinds.Contains(normalized))
            return Fail($"Kind must be one of {string.Join(", ", Kinds)}.");
        if (qtyMultiplier <= 0)
            return Fail("QtyMultiplier must be greater than zero.");
        if (normalized == Primary && qtyMultiplier != 1m)
            return Fail("A PRIMARY barcode scans as exactly 1 base unit; " +
                        "use PACK for a multiplier.");
        return Result<SkuBarcode>.Success(new SkuBarcode
        {
            Id = Guid.NewGuid(), SkuId = skuId, Barcode = code,
            Kind = normalized, QtyMultiplier = qtyMultiplier,
            UomCode = string.IsNullOrWhiteSpace(uomCode)
                ? null : uomCode.Trim().ToUpperInvariant(),
        });
        static Result<SkuBarcode> Fail(string m) =>
            Result<SkuBarcode>.Failure(Errors.Validation(m));
    }

    /// <summary>Deactivation, not delete: scan history keeps its meaning,
    /// and a deactivated barcode stops resolving (manager flow).</summary>
    public void Deactivate() => IsActive = false;
}

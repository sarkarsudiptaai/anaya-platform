using System.Text.Json;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application;

/// <summary>
/// Money-authority policy (Slice 6, config Pos:*; adopted defaults,
/// reversible): selling prices are tax-inclusive (Indian MRP retail);
/// a cashier may discount up to 10% of a line with a reason code, above
/// that a manager approves; payout movements above ₹5,000 need a manager;
/// blind-close variance beyond ₹100 needs a reason + manager sign-off;
/// holds expire after 4 hours; drawer drop is prompted above ₹50,000.
/// Place-of-supply: Pos:StoreStateCode vs Pos:CustomerStateCode default —
/// equal (or unset) is intra-state CGST+SGST, different is IGST.
/// </summary>
public sealed record MoneyAuthorityOptions(
    bool PriceIncludesTax = true,
    decimal CashierDiscountCapPercent = 10m,
    decimal PayoutApprovalThreshold = 5000m,
    decimal VarianceApprovalThreshold = 100m,
    double HoldExpiryHours = 4,
    decimal DrawerLimit = 50000m,
    string? StoreStateCode = null,
    string SeriesCode = "INV");

/// <summary>What the server resolved for one line (S-E2.3/S-E2.4).</summary>
public sealed record ResolvedLineMoney(
    decimal UnitPrice, decimal? Mrp, decimal TaxRate, decimal CessRate,
    string? HsnCode, bool TaxInclusive, bool InterState, string PriceSource,
    Guid? PriceListId, long? PackVersion, string Explain);

/// <summary>
/// Server price + tax authority for online line-add (Slice 6,
/// S-E2.3/S-E2.4). The client UnitPrice/TaxRate are claims, never truth:
/// price comes from the store's effective price list in the master pack
/// (Pricing propagation, S-E3.5), GST rate from the SKU's HSN master in
/// the pack. Unknown price or unknown HSN/slab fails loudly — there is
/// no silent ₹0.01 bill and no silent 0% GST. The only way past is a
/// manager override (pos.price.override / pos.tax.override, approver
/// token + reason, audited by the caller). Offline ingestion does NOT
/// use this resolver: the charged price stands (Slice 5 rule intact).
/// </summary>
public sealed class MoneyAuthorityResolver
{
    private readonly IMasterPackRepository? _pack;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly MoneyAuthorityOptions _options;

    public MoneyAuthorityResolver(IMasterPackRepository? pack,
        IStorePriceListAssignmentRepository? assignments,
        MoneyAuthorityOptions? options = null)
    {
        _pack = pack;
        _assignments = assignments;
        _options = options ?? new MoneyAuthorityOptions();
    }

    public MoneyAuthorityOptions Options => _options;

    /// <summary>True when production wiring supplied the pack: authority
    /// is then unconditional. Optional only so pre-Slice-6 unit
    /// constructions keep compiling (the DeviceGuard convention).</summary>
    public bool Enforced => _pack is not null;

    public async Task<Result<ResolvedLineMoney>> ResolveAsync(Guid storeId,
        Guid skuId, string? customerStateCode, CancellationToken ct)
    {
        if (_pack is null)
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                "Money authority is not wired (no master pack repository)."));
        }

        var skuItem = await _pack.GetSkuItemAsync(skuId, ct);
        if (skuItem is null)
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                $"SKU {skuId} is not in the master pack — the server cannot " +
                "price or tax it. Sync masters (Catalog/Pricing propagation) " +
                "before selling it online."));
        }

        var hsnCode = ReadString(skuItem.Payload, "hsnCode");
        if (string.IsNullOrWhiteSpace(hsnCode))
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                "SKU has no HSN code in the master pack — GST cannot be " +
                "determined and 0% is never assumed. Fix the SKU master " +
                "or use a manager tax override with a reason."));
        }

        decimal? gstRate = null;
        decimal cessRate = 0m;
        foreach (var item in await _pack.ListItemsAsync("ALL", MasterPackItem.Hsn, ct))
        {
            if (!string.Equals(ReadString(item.Payload, "hsnCode"), hsnCode,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            gstRate = ReadDecimal(item.Payload, "gstRate");
            cessRate = ReadDecimal(item.Payload, "cessRate") ?? 0m;
            break;
        }
        if (gstRate is null)
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                $"No HSN master / GST slab for HSN {hsnCode} in the master " +
                "pack — tax fails closed, never silent 0%. Create the HSN " +
                "master in Catalog or use a manager tax override."));
        }

        Guid? priceListId = null;
        if (_assignments is not null)
        {
            var assignment = (await _assignments.ListAsync(
                a => a.StoreId == storeId, new PaginationParams(1, 1), ct))
                .Items.FirstOrDefault();
            priceListId = assignment?.PriceListId;
        }
        if (priceListId is null)
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                "This store has no price list assigned — the server has no " +
                "price authority for it. Assign a price list to the store " +
                "(Devices / store price-list assignment) before selling."));
        }

        var priceItem = await _pack.GetPriceItemAsync(priceListId.Value, skuId, ct);
        var sellingPrice = priceItem is null
            ? null : ReadDecimal(priceItem.Payload, "sellingPrice");
        if (priceItem is null || sellingPrice is null or <= 0)
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                $"No effective price for SKU {skuId} in this store's price " +
                "list — client price is not trusted online. Publish the " +
                "price in Pricing or use a manager price override."));
        }

        // Effective-dating: a future/expired price is not authority.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var validFrom = ReadDate(priceItem.Payload, "validFrom");
        var validTo = ReadDate(priceItem.Payload, "validTo");
        if ((validFrom is { } from && from > today)
            || (validTo is { } to && to < today))
        {
            return Result<ResolvedLineMoney>.Failure(Errors.Validation(
                $"The price for SKU {skuId} is not effective today " +
                $"(valid {validFrom} to {validTo}). Publish a current price."));
        }

        var mrp = ReadDecimal(priceItem.Payload, "mrp");
        var taxInclusive = ReadBool(priceItem.Payload, "taxInclusive")
            ?? _options.PriceIncludesTax;
        var interState = IsInterState(customerStateCode);
        return Result<ResolvedLineMoney>.Success(new ResolvedLineMoney(
            sellingPrice.Value, mrp, gstRate.Value, cessRate, hsnCode,
            taxInclusive, interState, "SERVER_PACK", priceListId,
            priceItem.PackVersion,
            $"price {sellingPrice.Value} from price list {priceListId} " +
            $"(pack v{priceItem.PackVersion}), GST {gstRate.Value}% from " +
            $"HSN {hsnCode}, {(taxInclusive ? "tax-inclusive" : "tax-exclusive")}, " +
            $"{(interState ? "IGST" : "CGST+SGST")}"));
    }

    public bool IsInterState(string? customerStateCode) =>
        !string.IsNullOrWhiteSpace(_options.StoreStateCode)
        && !string.IsNullOrWhiteSpace(customerStateCode)
        && !string.Equals(_options.StoreStateCode.Trim(),
            customerStateCode.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static decimal? ReadDecimal(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var v)
                && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
        }
        catch (JsonException) { return null; }
    }

    internal static string? ReadString(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    internal static bool? ReadBool(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var v)
                && v.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? v.GetBoolean() : null;
        }
        catch (JsonException) { return null; }
    }

    internal static DateOnly? ReadDate(string payload, string property)
    {
        var text = ReadString(payload, property);
        return text is not null && DateOnly.TryParse(text[..Math.Min(10, text.Length)],
            out var date) ? date : null;
    }
}

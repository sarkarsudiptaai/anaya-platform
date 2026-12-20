using System.Text.Json;
using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>
/// Slice 11 Catalog platform (E9): custom attributes (S-E9.1), variant
/// matrix generation (S-E9.8), UoM policy (S-E9.9), HSN tenant override +
/// effective dating (S-E9.16/S-E9.18), catalog completeness — media, kits,
/// substitutes, lifecycle (S-E9.17). RQ-06/RQ-08 shape adopted from the
/// audit's standard practice, reversible: base_uom_id stays NOT NULL on
/// SKU (stock UoM), purchase/sale UoM are policy over conversions.
/// </summary>
public abstract class CatalogPlatformEntity : IAuditable
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    protected static string Req(string? v) => (v ?? string.Empty).Trim();
    protected static string? Opt(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>Tenant-defined attribute for an entity type (SKU/CUSTOMER/
/// SUPPLIER/ORDER/...). Typed + validated; searchable values are stored
/// typed (not one JSON blob) so reporting can dimension on them.</summary>
public sealed class AttributeDefinition : CatalogPlatformEntity
{
    public string EntityType { get; private set; } = "";
    public string Code { get; private set; } = "";
    public string Label { get; private set; } = "";
    public string DataType { get; private set; } = "TEXT"; // TEXT|NUMBER|BOOL|DATE|ENUM
    public bool IsRequired { get; private set; }
    public bool IsSearchable { get; private set; } = true;
    public string? EnumValuesJson { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    private AttributeDefinition() { }
    public static Result<AttributeDefinition> Create(string entityType, string code, string label,
        string dataType, bool isRequired, bool isSearchable, IReadOnlyList<string>? enumValues, int sortOrder)
    {
        var type = Req(dataType).ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(entityType) || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(label))
            return Result<AttributeDefinition>.Failure(Errors.Validation("EntityType, Code and Label are required."));
        if (type is not ("TEXT" or "NUMBER" or "BOOL" or "DATE" or "ENUM"))
            return Result<AttributeDefinition>.Failure(Errors.Validation("DataType must be TEXT, NUMBER, BOOL, DATE or ENUM."));
        if (type == "ENUM" && (enumValues is null || enumValues.Count == 0))
            return Result<AttributeDefinition>.Failure(Errors.Validation("ENUM attributes need enum values."));
        return Result<AttributeDefinition>.Success(new AttributeDefinition
        {
            EntityType = Req(entityType).ToUpperInvariant(), Code = Req(code).ToLowerInvariant(),
            Label = Req(label), DataType = type, IsRequired = isRequired, IsSearchable = isSearchable,
            EnumValuesJson = enumValues is null ? null : JsonSerializer.Serialize(enumValues),
            SortOrder = sortOrder,
        });
    }
    public IReadOnlyList<string> EnumValues => EnumValuesJson is null
        ? Array.Empty<string>()
        : JsonSerializer.Deserialize<List<string>>(EnumValuesJson) ?? new List<string>();
    public void Deactivate() => IsActive = false;
}

public sealed class AttributeValue : CatalogPlatformEntity
{
    public Guid DefinitionId { get; private set; }
    public string EntityType { get; private set; } = "";
    public Guid EntityId { get; private set; }
    public string? ValueText { get; private set; }
    public decimal? ValueNumber { get; private set; }
    public bool? ValueBool { get; private set; }
    public DateOnly? ValueDate { get; private set; }
    private AttributeValue() { }
    public static Result<AttributeValue> Create(AttributeDefinition definition, Guid entityId, string? rawValue)
    {
        if (entityId == Guid.Empty) return Result<AttributeValue>.Failure(Errors.Validation("EntityId is required."));
        var check = AttributeEngine.Validate(definition, rawValue);
        if (check.IsFailure) return Result<AttributeValue>.Failure(check.Error!);
        var value = new AttributeValue
        { DefinitionId = definition.Id, EntityType = definition.EntityType, EntityId = entityId };
        value.Apply(definition, rawValue);
        return Result<AttributeValue>.Success(value);
    }
    public Result Update(AttributeDefinition definition, string? rawValue)
    {
        var check = AttributeEngine.Validate(definition, rawValue);
        if (check.IsFailure) return check;
        Apply(definition, rawValue);
        return Result.Success();
    }
    private void Apply(AttributeDefinition definition, string? raw)
    {
        ValueText = null; ValueNumber = null; ValueBool = null; ValueDate = null;
        if (string.IsNullOrWhiteSpace(raw)) return;
        var v = raw.Trim();
        switch (definition.DataType)
        {
            case "NUMBER": ValueNumber = decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture); ValueText = v; break;
            case "BOOL": ValueBool = bool.Parse(v); ValueText = v.ToLowerInvariant(); break;
            case "DATE": ValueDate = DateOnly.Parse(v); ValueText = v; break;
            default: ValueText = v; break;
        }
    }
    public string? DisplayValue => ValueText;
}

public static class AttributeEngine
{
    public static Result Validate(AttributeDefinition definition, string? rawValue)
    {
        if (!definition.IsActive) return Result.Failure(Errors.Validation($"Attribute '{definition.Code}' is inactive."));
        if (string.IsNullOrWhiteSpace(rawValue))
            return definition.IsRequired
                ? Result.Failure(Errors.Validation($"Attribute '{definition.Label}' is required."))
                : Result.Success();
        var v = rawValue.Trim();
        var ok = definition.DataType switch
        {
            "NUMBER" => decimal.TryParse(v, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out _),
            "BOOL" => bool.TryParse(v, out _),
            "DATE" => DateOnly.TryParse(v, out _),
            "ENUM" => definition.EnumValues.Contains(v, StringComparer.OrdinalIgnoreCase),
            _ => v.Length <= 500,
        };
        return ok ? Result.Success() : Result.Failure(Errors.Validation(
            $"Value '{v}' is not valid for attribute '{definition.Label}' ({definition.DataType}" +
            (definition.DataType == "ENUM" ? $": {string.Join("|", definition.EnumValues)}" : "") + ")."));
    }

    /// <summary>Required-attribute completeness for one entity.</summary>
    public static IReadOnlyList<string> MissingRequired(
        IEnumerable<AttributeDefinition> definitions, IEnumerable<AttributeValue> values)
    {
        var present = values.Where(v => v.DisplayValue is not null).Select(v => v.DefinitionId).ToHashSet();
        return definitions.Where(d => d.IsActive && d.IsRequired && !present.Contains(d.Id))
            .Select(d => d.Code).ToList();
    }
}

/// <summary>Tenant HSN rate override, effective-dated (S-E9.16). The global
/// HSN master stays globally unique; a tenant override wins for that tenant
/// inside its effective window without breaking other tenants.</summary>
public sealed class HsnTenantRate : CatalogPlatformEntity
{
    public string HsnCode { get; private set; } = "";
    public decimal GstRate { get; private set; }
    public decimal CessRate { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string? Reason { get; private set; }
    private HsnTenantRate() { }
    public static Result<HsnTenantRate> Create(string hsnCode, decimal gstRate, decimal cessRate,
        DateOnly effectiveFrom, DateOnly? effectiveTo, string? reason)
    {
        if (string.IsNullOrWhiteSpace(hsnCode)) return Result<HsnTenantRate>.Failure(Errors.Validation("HsnCode is required."));
        if (gstRate < 0 || cessRate < 0) return Result<HsnTenantRate>.Failure(Errors.Validation("Rates cannot be negative."));
        if (effectiveTo is { } to && to < effectiveFrom)
            return Result<HsnTenantRate>.Failure(Errors.Validation("EffectiveTo cannot be before EffectiveFrom."));
        return Result<HsnTenantRate>.Success(new HsnTenantRate
        {
            HsnCode = Req(hsnCode), GstRate = gstRate, CessRate = cessRate,
            EffectiveFrom = effectiveFrom, EffectiveTo = effectiveTo, Reason = Opt(reason),
        });
    }
    public bool EffectiveOn(DateOnly date) => date >= EffectiveFrom && (EffectiveTo is null || date <= EffectiveTo);
    public Result EndDate(DateOnly effectiveTo)
    {
        if (effectiveTo < EffectiveFrom) return Result.Failure(Errors.Validation("EffectiveTo cannot be before EffectiveFrom."));
        EffectiveTo = effectiveTo; return Result.Success();
    }
}

/// <summary>Rate resolution order (adopted): tenant override effective on the
/// date → tax slab effective on the date → global HSN master → unknown
/// (fail closed, never 0%).</summary>
public static class TaxRateResolver
{
    public sealed record ResolvedRate(decimal GstRate, decimal CessRate, string Source, string Explain);
    public static Result<ResolvedRate> Resolve(string hsnCode, DateOnly on,
        IEnumerable<HsnTenantRate> tenantOverrides, IEnumerable<TaxSlab> slabs, HsnMaster? global)
    {
        var over = tenantOverrides
            .Where(o => string.Equals(o.HsnCode, hsnCode, StringComparison.OrdinalIgnoreCase) && o.EffectiveOn(on))
            .OrderByDescending(o => o.EffectiveFrom).FirstOrDefault();
        if (over is not null)
            return Result<ResolvedRate>.Success(new ResolvedRate(over.GstRate, over.CessRate, "TENANT_OVERRIDE",
                $"Tenant override for HSN {hsnCode} effective {over.EffectiveFrom}: GST {over.GstRate}%, cess {over.CessRate}%."));
        // Slab code convention: slab Code carries the HSN or a rate code the
        // SKU references; here slabs are matched by code == HSN when present.
        var slab = slabs.Where(s => string.Equals(s.Code, hsnCode, StringComparison.OrdinalIgnoreCase)
                && (s.EffectiveFrom is null || s.EffectiveFrom <= on)
                && (s.EffectiveTo is null || s.EffectiveTo >= on)
                && s.IgstRate is not null)
            .OrderByDescending(s => s.EffectiveFrom).FirstOrDefault();
        if (slab is not null)
            return Result<ResolvedRate>.Success(new ResolvedRate(slab.IgstRate!.Value, 0, "TAX_SLAB",
                $"Tax slab {slab.Code} effective {slab.EffectiveFrom}: GST {slab.IgstRate}%."));
        if (global?.GstRate is { } rate)
            return Result<ResolvedRate>.Success(new ResolvedRate(rate, 0, "GLOBAL_HSN",
                $"Global HSN master {hsnCode}: GST {rate}%."));
        return Result<ResolvedRate>.Failure(Errors.Validation(
            $"No GST rate for HSN {hsnCode} on {on} — tax fails closed, never silent 0%."));
    }
}

/// <summary>Per-SKU UoM policy (S-E9.9): stock UoM = SKU base UoM (NOT NULL,
/// adopted RQ-08 answer); purchase/sale UoM convert through SkuUomConversion.</summary>
public sealed class SkuUomPolicy : CatalogPlatformEntity
{
    public Guid SkuId { get; private set; }
    public Guid StockUomId { get; private set; }
    public Guid? PurchaseUomId { get; private set; }
    public Guid? SaleUomId { get; private set; }
    public bool AllowFractional { get; private set; }
    public decimal? MinSaleQty { get; private set; }
    private SkuUomPolicy() { }
    public static Result<SkuUomPolicy> Create(Guid skuId, Guid stockUomId, Guid? purchaseUomId,
        Guid? saleUomId, bool allowFractional, decimal? minSaleQty)
    {
        if (skuId == Guid.Empty || stockUomId == Guid.Empty)
            return Result<SkuUomPolicy>.Failure(Errors.Validation("SkuId and StockUomId are required (base UoM is NOT NULL)."));
        if (minSaleQty is <= 0) return Result<SkuUomPolicy>.Failure(Errors.Validation("MinSaleQty must be positive."));
        return Result<SkuUomPolicy>.Success(new SkuUomPolicy
        {
            SkuId = skuId, StockUomId = stockUomId, PurchaseUomId = purchaseUomId,
            SaleUomId = saleUomId, AllowFractional = allowFractional, MinSaleQty = minSaleQty,
        });
    }
    public void UpdateFrom(SkuUomPolicy other)
    {
        StockUomId = other.StockUomId; PurchaseUomId = other.PurchaseUomId; SaleUomId = other.SaleUomId;
        AllowFractional = other.AllowFractional; MinSaleQty = other.MinSaleQty;
    }
    public Result ValidateSaleQty(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Quantity must be positive."));
        if (!AllowFractional && qty != Math.Truncate(qty))
            return Result.Failure(Errors.Validation("Fractional quantity is not allowed for this SKU."));
        if (MinSaleQty is { } min && qty < min)
            return Result.Failure(Errors.Validation($"Quantity {qty} is below the minimum sale qty {min}."));
        return Result.Success();
    }
}

public static class UomConverter
{
    /// <summary>Convert qty between UoMs for a SKU: identity, direct factor, or
    /// inverse factor. Unknown conversion fails closed.</summary>
    public static Result<decimal> Convert(decimal qty, Guid fromUomId, Guid toUomId,
        IEnumerable<SkuUomConversion> conversions)
    {
        if (fromUomId == toUomId) return Result<decimal>.Success(qty);
        var list = conversions.ToList();
        var direct = list.FirstOrDefault(c => c.FromUomId == fromUomId && c.ToUomId == toUomId);
        if (direct is not null) return Result<decimal>.Success(qty * direct.Factor);
        var inverse = list.FirstOrDefault(c => c.FromUomId == toUomId && c.ToUomId == fromUomId);
        if (inverse is not null) return Result<decimal>.Success(qty / inverse.Factor);
        return Result<decimal>.Failure(Errors.Validation(
            "No UoM conversion is defined between these units for this SKU — conversion fails closed."));
    }
}

/// <summary>SKU media reference (S-E9.17). URL/reference only — storage is a
/// vendor/integration choice, not invented here.</summary>
public sealed class SkuMedia : CatalogPlatformEntity
{
    public Guid SkuId { get; private set; }
    public string Url { get; private set; } = "";
    public string MediaType { get; private set; } = "IMAGE";
    public int SortOrder { get; private set; }
    public bool IsPrimary { get; private set; }
    private SkuMedia() { }
    public static Result<SkuMedia> Create(Guid skuId, string url, string? mediaType, int sortOrder, bool isPrimary)
    {
        if (skuId == Guid.Empty || string.IsNullOrWhiteSpace(url))
            return Result<SkuMedia>.Failure(Errors.Validation("SkuId and Url are required."));
        var type = string.IsNullOrWhiteSpace(mediaType) ? "IMAGE" : Req(mediaType).ToUpperInvariant();
        if (type is not ("IMAGE" or "VIDEO" or "DOCUMENT"))
            return Result<SkuMedia>.Failure(Errors.Validation("MediaType must be IMAGE, VIDEO or DOCUMENT."));
        return Result<SkuMedia>.Success(new SkuMedia
        { SkuId = skuId, Url = Req(url), MediaType = type, SortOrder = sortOrder, IsPrimary = isPrimary });
    }
}

/// <summary>Kit/bundle component (S-E9.17). Explosion policy (adopted): a kit
/// sale deducts components (Inventory leg consumes the explosion); the kit
/// SKU itself carries price. Cycle-safe explosion below.</summary>
public sealed class KitComponent : CatalogPlatformEntity
{
    public Guid KitSkuId { get; private set; }
    public Guid ComponentSkuId { get; private set; }
    public decimal Qty { get; private set; }
    private KitComponent() { }
    public static Result<KitComponent> Create(Guid kitSkuId, Guid componentSkuId, decimal qty)
    {
        if (kitSkuId == Guid.Empty || componentSkuId == Guid.Empty)
            return Result<KitComponent>.Failure(Errors.Validation("KitSkuId and ComponentSkuId are required."));
        if (kitSkuId == componentSkuId) return Result<KitComponent>.Failure(Errors.Validation("A kit cannot contain itself."));
        if (qty <= 0) return Result<KitComponent>.Failure(Errors.Validation("Component qty must be positive."));
        return Result<KitComponent>.Success(new KitComponent { KitSkuId = kitSkuId, ComponentSkuId = componentSkuId, Qty = qty });
    }
}

public static class KitEngine
{
    public static Result<IReadOnlyList<(Guid SkuId, decimal Qty)>> Explode(
        Guid kitSkuId, decimal qty, IReadOnlyList<KitComponent> components)
    {
        var result = new Dictionary<Guid, decimal>();
        var visiting = new HashSet<Guid>();
        Result Walk(Guid skuId, decimal multiplier)
        {
            var children = components.Where(c => c.KitSkuId == skuId).ToList();
            if (children.Count == 0)
            {
                result[skuId] = result.GetValueOrDefault(skuId) + multiplier;
                return Result.Success();
            }
            if (!visiting.Add(skuId))
                return Result.Failure(Errors.Validation($"Kit cycle detected at SKU {skuId}."));
            foreach (var child in children)
            {
                var r = Walk(child.ComponentSkuId, multiplier * child.Qty);
                if (r.IsFailure) return r;
            }
            visiting.Remove(skuId);
            return Result.Success();
        }
        var walked = Walk(kitSkuId, qty);
        if (walked.IsFailure) return Result<IReadOnlyList<(Guid, decimal)>>.Failure(walked.Error!);
        // The kit itself is not a stock component when it has children.
        if (components.Any(c => c.KitSkuId == kitSkuId)) result.Remove(kitSkuId);
        return Result<IReadOnlyList<(Guid, decimal)>>.Success(
            result.Select(kv => (kv.Key, kv.Value)).ToList());
    }
}

public sealed class SkuSubstitute : CatalogPlatformEntity
{
    public Guid SkuId { get; private set; }
    public Guid SubstituteSkuId { get; private set; }
    public int Priority { get; private set; } = 1;
    public string? Reason { get; private set; }
    private SkuSubstitute() { }
    public static Result<SkuSubstitute> Create(Guid skuId, Guid substituteSkuId, int priority, string? reason)
    {
        if (skuId == Guid.Empty || substituteSkuId == Guid.Empty || skuId == substituteSkuId)
            return Result<SkuSubstitute>.Failure(Errors.Validation("SkuId and a different SubstituteSkuId are required."));
        return Result<SkuSubstitute>.Success(new SkuSubstitute
        { SkuId = skuId, SubstituteSkuId = substituteSkuId, Priority = Math.Max(1, priority), Reason = Opt(reason) });
    }
}

/// <summary>Variant matrix generation (S-E9.8): cartesian axes → child SKUs.</summary>
public static class VariantMatrixEngine
{
    public sealed record Axis(string Name, IReadOnlyList<string> Values);
    public sealed record ChildSpec(string SkuCodeSuffix, string NameSuffix, IReadOnlyList<(string Axis, string Value)> Attributes);

    public static Result<IReadOnlyList<ChildSpec>> Generate(IReadOnlyList<Axis> axes, int maxChildren = 500)
    {
        if (axes is null || axes.Count == 0)
            return Result<IReadOnlyList<ChildSpec>>.Failure(Errors.Validation("At least one variant axis is required."));
        if (axes.Any(a => string.IsNullOrWhiteSpace(a.Name) || a.Values is null || a.Values.Count == 0))
            return Result<IReadOnlyList<ChildSpec>>.Failure(Errors.Validation("Every axis needs a name and values."));
        var total = axes.Aggregate(1, (acc, a) => acc * a.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        if (total > maxChildren)
            return Result<IReadOnlyList<ChildSpec>>.Failure(Errors.Validation(
                $"Variant matrix would generate {total} children, above the cap of {maxChildren}."));
        var combos = new List<List<(string, string)>> { new() };
        foreach (var axis in axes)
        {
            var next = new List<List<(string, string)>>();
            foreach (var combo in combos)
                foreach (var value in axis.Values.Distinct(StringComparer.OrdinalIgnoreCase))
                    next.Add(new List<(string, string)>(combo) { (axis.Name.Trim(), value.Trim()) });
            combos = next;
        }
        var children = combos.Select(combo => new ChildSpec(
            string.Join("-", combo.Select(c => Slug(c.Item2))),
            string.Join(" / ", combo.Select(c => c.Item2)),
            combo)).ToList();
        return Result<IReadOnlyList<ChildSpec>>.Success(children);
    }

    private static string Slug(string value) =>
        new string(value.ToUpperInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray())
            .Trim('-');
}

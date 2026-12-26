using System.Text.Json;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Consumers;

/// <summary>
/// Slice A import applier (SKU): creates SKUs from committed import rows.
/// Idempotent per job via inbox; existing SKU code = applied (upsert-noop,
/// never overwrites masters silently). Category/UoM resolve by
/// categoryCode/uomCode when supplied, else the sole category / base UoM
/// when unambiguous — otherwise the row fails visibly in
/// ImportRowsApplied. Emits CatalogSkuCreated per new SKU.
/// </summary>
public sealed class CatalogImportApplyHandler(
    ICatalogDbContext db, IOutboxWriter outbox, ITenantProvider tenant)
{
    public async Task<Result> HandleAsync(ImportRowsApplyRequested evt,
        CancellationToken ct = default)
    {
        if (!string.Equals(evt.EntityType, "SKU", StringComparison.OrdinalIgnoreCase))
            return Result.Success();
        var inboxId = $"ImportApply:{evt.ImportJobId}";
        if (await db.InboxEvents.AnyAsync(i => i.EventId == inboxId, ct))
            return Result.Success();

        var rows = ImportRowJson.Parse(evt.RowsJson);
        var failures = new List<object>();
        var applied = 0;
        foreach (var (rowNumber, f) in rows)
        {
            try
            {
                var code = Get(f, "code");
                var name = Get(f, "name");
                if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException("code and name are required.");
                if (await db.Skus.AnyAsync(s => s.SkuCode == code, ct))
                { applied++; continue; }

                var categoryCode = Get(f, "categoryCode");
                var category = categoryCode is not null
                    ? await db.Categories.FirstOrDefaultAsync(
                        c => c.Code == categoryCode, ct)
                    : (await db.Categories.Take(2).ToListAsync(ct)) is { Count: 1 } one
                        ? one[0] : null;
                if (category is null)
                    throw new InvalidOperationException(categoryCode is not null
                        ? $"Category '{categoryCode}' not found."
                        : "categoryCode is required (tenant has multiple/no categories).");

                var uomCode = Get(f, "uomCode");
                var uom = uomCode is not null
                    ? await db.Uoms.FirstOrDefaultAsync(u => u.Code == uomCode, ct)
                    : await db.Uoms.FirstOrDefaultAsync(u => u.IsBase, ct);
                if (uom is null)
                    throw new InvalidOperationException(uomCode is not null
                        ? $"UoM '{uomCode}' not found."
                        : "uomCode is required (no base UoM configured).");

                var created = Domain.Sku.Create(code, name, category.Id, null,
                    uom.Id, Get(f, "makeOrBuy") ?? Domain.Sku.Buy,
                    Get(f, "hsnCode"), Get(f, "barcode"));
                if (created.IsFailure)
                    throw new InvalidOperationException(created.Error!.Message);
                var sku = created.Value!;
                sku.TenantId = tenant.TenantId;
                db.Skus.Add(sku);
                await outbox.AddAsync("Sku", sku.Id, nameof(CatalogSkuCreated),
                    new CatalogSkuCreated(tenant.TenantId, sku.Id, sku.SkuCode,
                        sku.Name, DateTimeOffset.UtcNow, sku.CategoryId,
                        sku.BrandId, sku.BaseUomId, sku.HsnCode, sku.Barcode,
                        sku.PluCode, sku.IsActive), ct);
                applied++;
            }
            catch (Exception ex) when (ex is InvalidOperationException)
            {
                failures.Add(new { rowNumber, error = ex.Message });
            }
        }

        db.InboxEvents.Add(new InboxEvent
        {
            EventId = inboxId, TenantId = evt.TenantId,
            ReceivedAt = DateTimeOffset.UtcNow,
            ProcessedAt = DateTimeOffset.UtcNow, Status = "PROCESSED",
        });
        await outbox.AddAsync("ImportJob", evt.ImportJobId,
            nameof(ImportRowsApplied),
            new ImportRowsApplied(evt.TenantId, evt.ImportJobId, evt.EntityType,
                applied, failures.Count, JsonSerializer.Serialize(failures),
                DateTimeOffset.UtcNow), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static string? Get(IReadOnlyDictionary<string, string> f, string key) =>
        f.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)
            ? v.Trim() : null;
}

internal static class ImportRowJson
{
    public static List<(int RowNumber, Dictionary<string, string> Fields)>
        Parse(string json)
    {
        var rows = new List<(int, Dictionary<string, string>)>();
        using var doc = JsonDocument.Parse(json);
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var fields = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            if (el.TryGetProperty("fields", out var f))
                foreach (var prop in f.EnumerateObject())
                    fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? "" : prop.Value.GetRawText();
            rows.Add((el.GetProperty("rowNumber").GetInt32(), fields));
        }
        return rows;
    }
}

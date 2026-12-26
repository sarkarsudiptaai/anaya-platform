using System.Globalization;
using System.Text.Json;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Slice A import applier (OPENING_STOCK): posts an IN ledger movement
/// (document OPENING_STOCK, idempotency import:{job}:{row}) through
/// StockPostingService — balance + ledger + valuation move together,
/// never a direct balance edit. Rows must carry skuId/storeId (codes
/// are labels and cannot resolve across services without an auth seam);
/// a row without ids fails visibly in ImportRowsApplied, never silently.
/// Inbox-idempotent per job.
/// </summary>
public sealed class InventoryImportApplyHandler(
    IInventoryDbContext db, StockPostingService posting,
    IOutboxWriter outbox)
{
    public async Task<Result> HandleAsync(ImportRowsApplyRequested evt,
        CancellationToken ct = default)
    {
        if (!string.Equals(evt.EntityType, "OPENING_STOCK",
                StringComparison.OrdinalIgnoreCase))
            return Result.Success();
        var inboxId = $"ImportApply:{evt.ImportJobId}";
        if (await db.InboxEvents.AnyAsync(i => i.EventId == inboxId, ct))
            return Result.Success();

        var failures = new List<object>();
        var applied = 0;
        foreach (var (rowNumber, f) in Parse(evt.RowsJson))
        {
            if (!Guid.TryParse(Get(f, "skuId"), out var skuId)
                || !Guid.TryParse(Get(f, "storeId"), out var storeId))
            {
                failures.Add(new
                {
                    rowNumber,
                    error = "skuId and storeId are required to apply " +
                        "opening stock (skuCode/storeCode are labels only).",
                });
                continue;
            }
            if (!decimal.TryParse(Get(f, "qty"), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var qty) || qty <= 0)
            {
                failures.Add(new { rowNumber, error = "qty must be > 0." });
                continue;
            }
            decimal? unitCost = decimal.TryParse(Get(f, "unitCost"),
                NumberStyles.Number, CultureInfo.InvariantCulture, out var uc)
                ? uc : null;
            var posted = await posting.PostInAsync(skuId, storeId,
                "OPENING_STOCK", evt.ImportJobId,
                $"IMPORT-{evt.ImportJobId:N}"[..20], qty, null, null,
                $"import:{evt.ImportJobId:N}:{rowNumber}", ct,
                evt.TenantId, unitCost: unitCost);
            if (posted.IsSuccess)
                applied++;
            else
                failures.Add(new { rowNumber, error = posted.Error!.Message });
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

    private static List<(int, Dictionary<string, string>)> Parse(string json)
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

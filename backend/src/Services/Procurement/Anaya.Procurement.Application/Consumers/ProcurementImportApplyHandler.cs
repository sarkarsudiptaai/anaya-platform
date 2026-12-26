using System.Text.Json;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Consumers;

/// <summary>Slice C SUPPLIER import applier (deferred from Slice A):
/// creates suppliers from committed import rows. Existing code = applied
/// (upsert-noop, never overwrites masters silently). Idempotent per job
/// via inbox; per-row failures reported in ImportRowsApplied.</summary>
public sealed class ProcurementImportApplyHandler(
    IProcurementDbContext db, IOutboxWriter outbox, ITenantProvider tenant)
{
    public async Task<Result> HandleAsync(ImportRowsApplyRequested evt,
        CancellationToken ct = default)
    {
        if (!string.Equals(evt.EntityType, "SUPPLIER", StringComparison.OrdinalIgnoreCase))
            return Result.Success();
        var inboxId = $"ImportApply:{evt.ImportJobId}";
        if (await db.InboxEvents.AnyAsync(i => i.EventId == inboxId, ct))
            return Result.Success();

        var failures = new List<object>();
        var applied = 0;
        foreach (var (rowNumber, f) in ImportRowJson.Parse(evt.RowsJson))
        {
            try
            {
                var code = Get(f, "code");
                var name = Get(f, "name");
                if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException("code and name are required.");
                if (await db.Suppliers.AnyAsync(s => s.Code == code, ct))
                { applied++; continue; }
                var created = Domain.Supplier.Create(code, name, Get(f, "gstin"),
                    null, Get(f, "paymentTerms"));
                if (created.IsFailure)
                    throw new InvalidOperationException(created.Error!.Message);
                var supplier = created.Value!;
                supplier.TenantId = tenant.TenantId;
                db.Suppliers.Add(supplier);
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
        await outbox.AddAsync("ImportJob", evt.ImportJobId, nameof(ImportRowsApplied),
            new ImportRowsApplied(evt.TenantId, evt.ImportJobId, evt.EntityType,
                applied, failures.Count, JsonSerializer.Serialize(failures),
                DateTimeOffset.UtcNow), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static string? Get(IReadOnlyDictionary<string, string> f, string key) =>
        f.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
}

internal static class ImportRowJson
{
    public static List<(int RowNumber, Dictionary<string, string> Fields)> Parse(string json)
    {
        var rows = new List<(int, Dictionary<string, string>)>();
        using var doc = JsonDocument.Parse(json);
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (el.TryGetProperty("fields", out var f))
                foreach (var prop in f.EnumerateObject())
                    fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? "" : prop.Value.GetRawText();
            rows.Add((el.GetProperty("rowNumber").GetInt32(), fields));
        }
        return rows;
    }
}

using System.Text.Json;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Consumers;

/// <summary>
/// Slice A import applier (CUSTOMER): phone-first upsert through the
/// existing CreateCustomerCommand (normalised mobile is the key, D-3).
/// An existing phone is an applied no-op, never a duplicate. Code is
/// derived from the phone when the file carries none. Inbox-idempotent
/// per job; per-row failures reported via ImportRowsApplied.
/// </summary>
public sealed class CustomerImportApplyHandler(
    ICustomerDbContext db, ISender sender, IOutboxWriter outbox)
{
    public async Task<Result> HandleAsync(ImportRowsApplyRequested evt,
        CancellationToken ct = default)
    {
        if (!string.Equals(evt.EntityType, "CUSTOMER",
                StringComparison.OrdinalIgnoreCase))
            return Result.Success();
        var inboxId = $"ImportApply:{evt.ImportJobId}";
        if (await db.InboxEvents.AnyAsync(i => i.EventId == inboxId, ct))
            return Result.Success();

        var failures = new List<object>();
        var applied = 0;
        foreach (var (rowNumber, f) in Parse(evt.RowsJson))
        {
            var phone = Get(f, "phone");
            if (phone is null)
            {
                failures.Add(new { rowNumber, error = "phone is required." });
                continue;
            }
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            var code = Get(f, "code") ?? $"IMP-{digits}";
            var name = Get(f, "name") ?? phone;
            var result = await sender.Send(new CreateCustomerCommand(
                new CreateCustomerRequest(code, name, phone,
                    Get(f, "email"), null)), ct);
            if (result.IsSuccess
                || result.Error!.Code == "conflict")
                applied++;
            else
                failures.Add(new { rowNumber, error = result.Error!.Message });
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

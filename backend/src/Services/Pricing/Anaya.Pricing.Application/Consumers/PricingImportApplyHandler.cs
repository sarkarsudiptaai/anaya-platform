using System.Globalization;
using System.Text.Json;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application.Consumers;

/// <summary>Slice C PRICE import applier (deferred from Slice A): sets the
/// selling price via the existing SetPriceCommand (history + PricingPriceChanged
/// event included). Rows carry skuCode+price; skuId is required to resolve
/// across services (codes alone cannot — same rule as OPENING_STOCK), and
/// priceListCode selects the list, else the sole ACTIVE list when
/// unambiguous. Per-row failures are reported, never silent. Idempotent
/// per job via the inbox store.</summary>
public sealed class PricingImportApplyHandler(
    IPriceListRepository lists, IInboxStore inbox, IOutboxWriter outbox,
    IPricingUnitOfWork uow, ITenantProvider tenant, ISender sender)
{
    public async Task<Result> HandleAsync(ImportRowsApplyRequested evt,
        CancellationToken ct = default)
    {
        if (!string.Equals(evt.EntityType, "PRICE", StringComparison.OrdinalIgnoreCase))
            return Result.Success();
        if (!await inbox.TryRecordAsync($"ImportApply:{evt.ImportJobId}", evt.TenantId, ct))
            return Result.Success();

        var failures = new List<object>();
        var applied = 0;
        foreach (var (rowNumber, f) in ImportRowJson.Parse(evt.RowsJson))
        {
            try
            {
                if (!Guid.TryParse(Get(f, "skuId"), out var skuId))
                    throw new InvalidOperationException(
                        "skuId is required (skuCode alone cannot resolve across services).");
                if (!decimal.TryParse(Get(f, "price"), NumberStyles.Number,
                        CultureInfo.InvariantCulture, out var price) || price < 0)
                    throw new InvalidOperationException("price must be a non-negative number.");
                var listCode = Get(f, "priceListCode");
                var page = await lists.ListAsync(
                    listCode is null ? l => l.Status == "ACTIVE" : l => l.Code == listCode,
                    new PaginationParams(1, 2), ct);
                var list = page.Items.Count == 1 ? page.Items[0] : null;
                if (list is null)
                    throw new InvalidOperationException(listCode is not null
                        ? $"Price list '{listCode}' not found."
                        : "priceListCode is required (tenant has multiple/no ACTIVE price lists).");
                var validFrom = DateOnly.TryParse(Get(f, "effectiveFrom"),
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? d : DateOnly.FromDateTime(DateTime.UtcNow);
                decimal? mrp = decimal.TryParse(Get(f, "mrp"), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var m) ? m : null;
                var result = await sender.Send(new SetPriceCommand(list.Id, skuId, mrp,
                    price, validFrom, null, $"Import job {evt.ImportJobId}", null), ct);
                if (result.IsFailure)
                    throw new InvalidOperationException(result.Error!.Message);
                applied++;
            }
            catch (Exception ex) when (ex is InvalidOperationException)
            {
                failures.Add(new { rowNumber, error = ex.Message });
            }
        }

        await outbox.AddAsync("ImportJob", evt.ImportJobId, nameof(ImportRowsApplied),
            new ImportRowsApplied(evt.TenantId, evt.ImportJobId, evt.EntityType,
                applied, failures.Count, JsonSerializer.Serialize(failures),
                DateTimeOffset.UtcNow), ct);
        await uow.SaveChangesAsync(ct);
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

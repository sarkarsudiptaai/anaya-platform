using System.Text.Json;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application;

/// <summary>Denomination blind count (S-E5.6): JSON map
/// {"500":2,"100":3,"0.5":4} → total. Null when malformed.</summary>
public static class DenominationCounter
{
    public static decimal? Sum(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var total = 0m;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!decimal.TryParse(prop.Name,
                        System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var denomination)
                    || denomination <= 0
                    || prop.Value.ValueKind != JsonValueKind.Number
                    || !prop.Value.TryGetInt32(out var count) || count < 0)
                {
                    return null;
                }
                total += denomination * count;
            }
            return total;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// X/Z breakdown builder (S-E5.7): tender-by-tender expected, tax split,
/// per-cashier totals, voids/discounts/refunds/movements for one day
/// session. X computes it live (non-resetting); Z freezes the same JSON
/// at close. Training and held/draft sales are excluded from money
/// totals and reported as counts only.
/// </summary>
public static class DayReportBuilder
{
    public static async Task<string> BuildAsync(ISaleRepository sales,
        ISaleLineRepository? lines, ISalePaymentRepository payments,
        IReadOnlyList<CashMovement> movements, DaySession session,
        decimal expectedCash, decimal? closingCash, CancellationToken ct)
    {
        var sessionSales = await ListAllAsync(sales,
            s => s.DaySessionId == session.Id, ct);
        var money = sessionSales.Where(s => !s.IsTraining
            && s.Status is Sale.Completed or Sale.Returned or Sale.Voided).ToList();
        var completed = money.Where(s => s.Status != Sale.Voided).ToList();

        var tenders = new Dictionary<string, decimal>();
        var cashierTotals = new Dictionary<string, decimal>();
        foreach (var sale in completed)
        {
            var pays = await ListAllAsync(payments, p => p.SaleId == sale.Id, ct);
            foreach (var pay in pays.Where(p =>
                         SalePayment.CountsTowardTotal(p.Status)))
            {
                tenders[pay.Method] = tenders.GetValueOrDefault(pay.Method)
                    + pay.Amount;
            }
            var cashier = sale.CashierId?.ToString() ?? "unknown";
            cashierTotals[cashier] = cashierTotals.GetValueOrDefault(cashier)
                + sale.GrandTotal;
        }

        decimal cgst = 0, sgst = 0, igst = 0, cess = 0;
        if (lines is not null)
        {
            foreach (var sale in completed)
            {
                var saleLines = await ListAllAsync(lines,
                    l => l.SaleId == sale.Id, ct);
                cgst += saleLines.Sum(l => l.CgstAmount);
                sgst += saleLines.Sum(l => l.SgstAmount);
                igst += saleLines.Sum(l => l.IgstAmount);
                cess += saleLines.Sum(l => l.CessAmount);
            }
        }

        var snapshot = new
        {
            daySessionId = session.Id,
            storeId = session.StoreId,
            tillId = session.TillId,
            businessDate = session.BusinessDate.ToString("yyyy-MM-dd"),
            openingCash = session.OpeningCash,
            expectedCash,
            closingCash,
            variance = closingCash.HasValue
                ? closingCash.Value - expectedCash : (decimal?)null,
            salesCount = completed.Count,
            grossSales = completed.Sum(s => s.GrandTotal),
            discountTotal = completed.Sum(s => s.DiscountTotal),
            taxTotal = completed.Sum(s => s.TaxTotal),
            cgst, sgst, igst, cess,
            voidCount = money.Count(s => s.Status == Sale.Voided),
            voidTotal = money.Where(s => s.Status == Sale.Voided)
                .Sum(s => s.GrandTotal),
            returnedCount = completed.Count(s => s.Status == Sale.Returned),
            heldCount = sessionSales.Count(s => s.Status == Sale.Held),
            heldValue = sessionSales.Where(s => s.Status == Sale.Held)
                .Sum(s => s.GrandTotal),
            trainingCount = sessionSales.Count(s => s.IsTraining),
            tenders,
            cashierTotals,
            movements = movements.GroupBy(m => m.MovementType)
                .ToDictionary(g => g.Key, g => g.Sum(m => m.SignedAmount)),
            movementNet = movements.Sum(m => m.SignedAmount),
            refundsCash = movements
                .Where(m => m.MovementType == CashMovement.RefundCash)
                .Sum(m => m.Amount),
        };
        return JsonSerializer.Serialize(snapshot);
    }

    internal static async Task<List<T>> ListAllAsync<T>(
        IRepository<T> repo, System.Linq.Expressions.Expression<Func<T, bool>> predicate,
        CancellationToken ct) where T : class
    {
        var all = new List<T>();
        var page = 1;
        while (true)
        {
            var batch = await repo.ListAsync(predicate,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100) break;
            page++;
        }
        return all;
    }
}

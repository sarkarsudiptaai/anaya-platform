using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Finance.Application.Commands.Payments;

/// <summary>
/// Shared reads for the payment handler: summing a payable's or
/// receivable's payments past the 100-row page size, so the outstanding
/// amount (and the status that follows from it) is always computed over
/// every payment, not just the first page.
/// </summary>
internal static class PaymentHelpers
{
    public static async Task<decimal> SumPaymentsForPayableAsync(
        IPaymentRepository payments, Guid payableId, CancellationToken ct)
    {
        var total = 0m;
        var page = 1;
        while (true)
        {
            var batch = await payments.ListAsync(p => p.PayableId == payableId,
                new PaginationParams(page, 100), ct);
            total += batch.Items.Sum(p => p.Amount);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return total;
    }

    public static async Task<decimal> SumPaymentsForReceivableAsync(
        IPaymentRepository payments, Guid receivableId, CancellationToken ct)
    {
        var total = 0m;
        var page = 1;
        while (true)
        {
            var batch = await payments.ListAsync(p => p.ReceivableId == receivableId,
                new PaginationParams(page, 100), ct);
            total += batch.Items.Sum(p => p.Amount);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return total;
    }
}

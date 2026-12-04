using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>Loads every line of an order, paging past the 100-row page size.</summary>
internal static class OrderLinesHelper
{
    public static async Task<List<OrderLine>> ListAllAsync(IOrderLineRepository lines,
        Guid orderId, CancellationToken ct)
    {
        var all = new List<OrderLine>();
        var page = 1;
        while (true)
        {
            var batch = await lines.ListAsync(l => l.OrderId == orderId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return all;
    }
}

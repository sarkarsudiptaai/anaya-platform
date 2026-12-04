using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>Loads every line of a fulfilment, paging past the 100-row page size.</summary>
internal static class FulfilmentLinesHelper
{
    public static async Task<List<FulfilmentLine>> ListAllAsync(
        IFulfilmentLineRepository lines, Guid fulfilmentId, CancellationToken ct)
    {
        var all = new List<FulfilmentLine>();
        var page = 1;
        while (true)
        {
            var batch = await lines.ListAsync(l => l.FulfilmentId == fulfilmentId,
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

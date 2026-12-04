using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Shared reads for the journal-entry handlers: loading an entry's lines
/// past the 100-row page size, and summing them (the totals the Post
/// command validates the balance against).
/// </summary>
internal static class JournalHelpers
{
    public static async Task<List<JournalLine>> ListAllLinesAsync(
        IJournalLineRepository lines, Guid journalEntryId, CancellationToken ct)
    {
        var all = new List<JournalLine>();
        var page = 1;
        while (true)
        {
            var batch = await lines.ListAsync(l => l.JournalEntryId == journalEntryId,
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

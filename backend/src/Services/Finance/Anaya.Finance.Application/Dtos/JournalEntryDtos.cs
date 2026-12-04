using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateJournalEntryRequest(string EntryNumber, DateOnly EntryDate,
    string SourceType, Guid SourceId, string? Narration, string? IdempotencyKey);

public sealed record UpdateJournalEntryRequest(string? Narration, DateOnly EntryDate);

public sealed record AddJournalLineRequest(Guid GlAccountId, decimal Debit, decimal Credit);

public sealed record JournalEntryResponse(Guid Id, string EntryNumber, DateOnly EntryDate,
    string SourceType, Guid SourceId, string Status, string? Narration,
    string? IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static JournalEntryResponse From(JournalEntry e) => new(e.Id, e.EntryNumber,
        e.EntryDate, e.SourceType, e.SourceId, e.Status, e.Narration, e.IdempotencyKey,
        e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record JournalLineResponse(Guid Id, Guid JournalEntryId, Guid GlAccountId,
    decimal Debit, decimal Credit,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static JournalLineResponse From(JournalLine e) => new(e.Id, e.JournalEntryId,
        e.GlAccountId, e.Debit, e.Credit, e.CreatedAt, e.UpdatedAt, e.Version);
}

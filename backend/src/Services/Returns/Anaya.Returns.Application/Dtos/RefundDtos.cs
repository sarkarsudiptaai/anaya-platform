using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

/// <summary>
/// No ReturnedValue here any more (D-A9, 2026-12-19): the cap is the
/// snapshot stored on the return lines at receipt, so the refund caller
/// cannot declare the value it is capped against. A stale client still
/// sending returnedValue is ignored by JSON binding — the stored cap wins.
/// </summary>
public sealed record CreateRefundRequest(decimal Amount, string Method);

public sealed record RefundResponse(Guid Id, Guid ReturnId, decimal Amount, string Method,
    string Status, DateTimeOffset? ProcessedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static RefundResponse From(Refund e) => new(e.Id, e.ReturnId, e.Amount, e.Method,
        e.Status, e.ProcessedAt, e.CreatedAt, e.UpdatedAt, e.Version);
}

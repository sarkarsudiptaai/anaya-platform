using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

public sealed record CreateRefundRequest(decimal Amount, string Method, decimal ReturnedValue);

public sealed record RefundResponse(Guid Id, Guid ReturnId, decimal Amount, string Method,
    string Status, DateTimeOffset? ProcessedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static RefundResponse From(Refund e) => new(e.Id, e.ReturnId, e.Amount, e.Method,
        e.Status, e.ProcessedAt, e.CreatedAt, e.UpdatedAt, e.Version);
}

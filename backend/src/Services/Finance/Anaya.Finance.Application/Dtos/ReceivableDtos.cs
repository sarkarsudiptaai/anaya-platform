using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateReceivableRequest(Guid? B2bCustomerId, Guid? OrderId,
    decimal Amount, DateOnly DueDate);

public sealed record UpdateReceivableRequest(decimal Amount, DateOnly DueDate);

public sealed record ReceivableResponse(Guid Id, Guid? B2bCustomerId, Guid? OrderId,
    decimal Amount, DateOnly DueDate, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ReceivableResponse From(Receivable e) => new(e.Id, e.B2bCustomerId,
        e.OrderId, e.Amount, e.DueDate, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}

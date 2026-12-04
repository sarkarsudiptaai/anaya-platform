using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreatePayableRequest(Guid SupplierId, Guid InvoiceId, decimal Amount,
    DateOnly DueDate);

public sealed record UpdatePayableRequest(decimal Amount, DateOnly DueDate);

public sealed record PayableResponse(Guid Id, Guid SupplierId, Guid InvoiceId,
    decimal Amount, DateOnly DueDate, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PayableResponse From(Payable e) => new(e.Id, e.SupplierId, e.InvoiceId,
        e.Amount, e.DueDate, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}

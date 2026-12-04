using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreatePaymentRequest(Guid? PayableId, Guid? ReceivableId,
    decimal Amount, string Method, DateTimeOffset PaidAt, string? Reference);

public sealed record PaymentResponse(Guid Id, Guid? PayableId, Guid? ReceivableId,
    decimal Amount, string Method, DateTimeOffset PaidAt, string? Reference,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PaymentResponse From(Payment e) => new(e.Id, e.PayableId, e.ReceivableId,
        e.Amount, e.Method, e.PaidAt, e.Reference, e.CreatedAt, e.UpdatedAt, e.Version);
}

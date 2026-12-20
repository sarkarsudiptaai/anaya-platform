using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

/// <summary>
/// One line at receipt. ReturnedValue is the price snapshot of the returned
/// goods on this line (line total, from the source sale/order), stored once
/// and used as the refund cap (D-A9). Optional on the wire for compatibility
/// — omitted means 0, and a return whose lines total 0 cannot be refunded.
/// </summary>
public sealed record AddReturnLineRequest(Guid SkuId, decimal QtyReturned, string Condition,
    decimal ReturnedValue = 0m, decimal TaxAmount = 0m, decimal CgstAmount = 0m,
    decimal SgstAmount = 0m, decimal IgstAmount = 0m, decimal CessAmount = 0m);

public sealed record UpdateReturnLineRequest(string Condition, decimal QtyRestocked,
    decimal QtyDisposed);

public sealed record CreateReturnRequest(string ReturnNumber, string SourceType, Guid SourceId,
    Guid? StoreId, Guid? CustomerId, string ReasonCode, DateOnly ReturnDate,
    string IdempotencyKey, IReadOnlyList<AddReturnLineRequest> Lines,
    string? CustomerPhone = null);

public sealed record ReturnResponse(Guid Id, string ReturnNumber, string SourceType,
    Guid SourceId, Guid? StoreId, Guid? CustomerId, string Status, string ReasonCode,
    DateOnly ReturnDate, string IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    string? CustomerPhone = null)
{
    public static ReturnResponse From(Return e) => new(e.Id, e.ReturnNumber, e.SourceType,
        e.SourceId, e.StoreId, e.CustomerId, e.Status, e.ReasonCode, e.ReturnDate,
        e.IdempotencyKey, e.CreatedAt, e.UpdatedAt, e.Version, e.CustomerPhone);
}

public sealed record ReturnLineResponse(Guid Id, Guid ReturnId, Guid SkuId,
    decimal QtyReturned, decimal QtyRestocked, decimal QtyDisposed, string Condition,
    decimal ReturnedValue,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    decimal TaxAmount = 0m, decimal CgstAmount = 0m, decimal SgstAmount = 0m,
    decimal IgstAmount = 0m, decimal CessAmount = 0m)
{
    public static ReturnLineResponse From(ReturnLine e) => new(e.Id, e.ReturnId, e.SkuId,
        e.QtyReturned, e.QtyRestocked, e.QtyDisposed, e.Condition, e.ReturnedValue,
        e.CreatedAt, e.UpdatedAt, e.Version, e.TaxAmount, e.CgstAmount,
        e.SgstAmount, e.IgstAmount, e.CessAmount);
}

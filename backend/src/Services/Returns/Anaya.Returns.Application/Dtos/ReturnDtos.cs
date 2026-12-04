using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

public sealed record AddReturnLineRequest(Guid SkuId, decimal QtyReturned, string Condition);

public sealed record UpdateReturnLineRequest(string Condition, decimal QtyRestocked,
    decimal QtyDisposed);

public sealed record CreateReturnRequest(string ReturnNumber, string SourceType, Guid SourceId,
    Guid? StoreId, Guid? CustomerId, string ReasonCode, DateOnly ReturnDate,
    string IdempotencyKey, IReadOnlyList<AddReturnLineRequest> Lines);

public sealed record ReturnResponse(Guid Id, string ReturnNumber, string SourceType,
    Guid SourceId, Guid? StoreId, Guid? CustomerId, string Status, string ReasonCode,
    DateOnly ReturnDate, string IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ReturnResponse From(Return e) => new(e.Id, e.ReturnNumber, e.SourceType,
        e.SourceId, e.StoreId, e.CustomerId, e.Status, e.ReasonCode, e.ReturnDate,
        e.IdempotencyKey, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record ReturnLineResponse(Guid Id, Guid ReturnId, Guid SkuId,
    decimal QtyReturned, decimal QtyRestocked, decimal QtyDisposed, string Condition,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ReturnLineResponse From(ReturnLine e) => new(e.Id, e.ReturnId, e.SkuId,
        e.QtyReturned, e.QtyRestocked, e.QtyDisposed, e.Condition,
        e.CreatedAt, e.UpdatedAt, e.Version);
}

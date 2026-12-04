using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record ScrapRecordResponse(Guid Id, Guid WoId, Guid SkuId,
    decimal Qty, string ReasonCode, DateTimeOffset CreatedAt)
{
    public static ScrapRecordResponse From(ScrapRecord s) =>
        new(s.Id, s.WoId, s.SkuId, s.Qty, s.ReasonCode, s.CreatedAt);
}

public sealed record RecordScrapRequest(Guid WoId, Guid SkuId,
    decimal Qty, string ReasonCode);

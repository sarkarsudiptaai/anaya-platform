using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record BomLineResponse(Guid Id, Guid BomId, Guid RawSkuId, Guid? UomId,
    decimal QtyPerUnit, decimal? ScrapPct, DateTimeOffset CreatedAt)
{
    public static BomLineResponse From(BomLine l) =>
        new(l.Id, l.BomId, l.RawSkuId, l.UomId, l.QtyPerUnit, l.ScrapPct, l.CreatedAt);
}

public sealed record BomResponse(Guid Id, Guid FgSkuId, int Version, string Status,
    DateOnly? EffectiveFrom, IReadOnlyList<BomLineResponse> Lines,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    /// <summary>
    /// Lines are populated by GetById. List responses pass an empty list — use
    /// GetById when the lines are needed. Version is the BILL version, not a
    /// row version.
    /// </summary>
    public static BomResponse From(Bom bom, IReadOnlyList<BomLine> lines) =>
        new(bom.Id, bom.FgSkuId, bom.Version, bom.Status, bom.EffectiveFrom,
            lines.Select(BomLineResponse.From).ToList(),
            bom.CreatedAt, bom.UpdatedAt);
}

public sealed record CreateBomLineItem(Guid RawSkuId, Guid? UomId, decimal QtyPerUnit, decimal? ScrapPct);

public sealed record CreateBomRequest(Guid FgSkuId, int Version, DateOnly? EffectiveFrom,
    IReadOnlyList<CreateBomLineItem> Lines);

public sealed record AddBomLineRequest(Guid RawSkuId, Guid? UomId, decimal QtyPerUnit, decimal? ScrapPct);

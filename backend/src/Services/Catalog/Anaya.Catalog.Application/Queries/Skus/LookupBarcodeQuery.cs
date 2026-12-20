using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Skus;

/// <summary>
/// Exact barcode lookup at catalogue scale (S-E2.13): indexed equality on
/// barcode / PLU, never a paged scan — a barcode beyond the first 100 SKUs
/// resolves. Order: exact barcode → PLU key → embedded weight/price
/// EAN-13 (item reference = PLU) → SKU code. Not found returns a manager
/// flow hint: a manager with catalog.write creates/links the SKU, the
/// cashier never invents a price.
/// </summary>
public sealed record BarcodeLookupResponse(SkuResponse Sku, string MatchKind,
    decimal? Quantity, decimal? EmbeddedPrice, string? EmbeddedKind,
    decimal QtyMultiplier = 1m, string? BarcodeKind = null,
    string? Gs1BatchLot = null, DateOnly? Gs1ExpiryDate = null,
    string? Gs1Serial = null)
{
    public const string Barcode = "BARCODE";
    public const string Plu = "PLU";
    public const string Embedded = "EMBEDDED";
    public const string SkuCode = "SKU_CODE";
    /// <summary>Matched a pack/alias row in the barcode register (S-E6.2).</summary>
    public const string Register = "REGISTER";
    /// <summary>Matched via a GS1 element string's GTIN (S-E6.1/S-E6.2).</summary>
    public const string Gs1 = "GS1";
}

public sealed record LookupBarcodeQuery(string Code) : IQuery<BarcodeLookupResponse>;

public sealed class LookupBarcodeQueryValidator : AbstractValidator<LookupBarcodeQuery>
{
    public LookupBarcodeQueryValidator() =>
        RuleFor(x => x.Code).NotEmpty().MaximumLength(128);
}

public sealed class LookupBarcodeQueryHandler
    : IRequestHandler<LookupBarcodeQuery, Result<BarcodeLookupResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly ISkuBarcodeRepository? _barcodes;
    public LookupBarcodeQueryHandler(ISkuRepository skus,
        ISkuBarcodeRepository? barcodes = null)
    {
        _skus = skus; _barcodes = barcodes;
    }

    public async Task<Result<BarcodeLookupResponse>> Handle(LookupBarcodeQuery query,
        CancellationToken ct)
    {
        var code = query.Code.Trim();
        // GS1 element string first: (01)GTIN(10)lot(17)expiry — the GTIN
        // resolves the SKU, lot/expiry/serial ride back for batch capture.
        if (Gs1Parser.TryParse(code, out var gs1) && gs1 is not null)
        {
            var ean = Gs1Parser.GtinToEan13(gs1.Gtin);
            var sku = await RegisterSkuAsync(gs1.Gtin!, ct)
                ?? (ean is null ? null : await RegisterSkuAsync(ean, ct));
            if (sku is null)
            {
                var legacy = await FirstAsync(s => s.Barcode == gs1.Gtin, ct)
                    ?? (ean is null ? null
                        : await FirstAsync(s => s.Barcode == ean, ct));
                if (legacy is not null) sku = (legacy, 1m, null);
            }
            if (sku is not null)
            {
                return Result<BarcodeLookupResponse>.Success(
                    new BarcodeLookupResponse(SkuResponse.From(sku.Value.Sku),
                        BarcodeLookupResponse.Gs1,
                        gs1.NetWeightKg ?? gs1.Count, null,
                        gs1.NetWeightKg is not null ? "GS1_WEIGHT" : null,
                        sku.Value.Multiplier, sku.Value.Kind,
                        gs1.BatchLot, gs1.ExpiryDate, gs1.Serial));
            }
        }
        // Barcode register (pack/alias) before the legacy primary column.
        var registered = await RegisterSkuAsync(code, ct);
        if (registered is not null)
        {
            return Result<BarcodeLookupResponse>.Success(
                new BarcodeLookupResponse(
                    SkuResponse.From(registered.Value.Sku),
                    BarcodeLookupResponse.Register, null, null, null,
                    registered.Value.Multiplier, registered.Value.Kind));
        }
        var byBarcode = await FirstAsync(s => s.Barcode == code, ct);
        if (byBarcode is not null) return Found(byBarcode, BarcodeLookupResponse.Barcode);
        var byPlu = await FirstAsync(s => s.PluCode == code, ct);
        if (byPlu is not null) return Found(byPlu, BarcodeLookupResponse.Plu);
        if (BarcodeParser.TryParseEmbedded(code, out var embedded) && embedded is not null)
        {
            var itemRef = embedded.ItemReference.TrimStart('0');
            var sku = await FirstAsync(
                s => s.PluCode == embedded.ItemReference || s.PluCode == itemRef, ct);
            if (sku is not null)
            {
                return Result<BarcodeLookupResponse>.Success(new BarcodeLookupResponse(
                    SkuResponse.From(sku), BarcodeLookupResponse.Embedded,
                    embedded.Quantity, embedded.EmbeddedPrice, embedded.Kind));
            }
        }
        var byCode = await FirstAsync(s => s.SkuCode == code, ct);
        if (byCode is not null) return Found(byCode, BarcodeLookupResponse.SkuCode);
        return Result<BarcodeLookupResponse>.Failure(Errors.NotFound(
            $"Barcode '{code}'. Manager flow: check the label, then a manager " +
            "(catalog.write) creates the SKU or links this barcode/PLU before selling."));
    }

    private async Task<(Sku Sku, decimal Multiplier, string? Kind)?>
        RegisterSkuAsync(string code, CancellationToken ct)
    {
        if (_barcodes is null) return null;
        var row = (await _barcodes.ListAsync(
            b => b.Barcode == code && b.IsActive,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (row is null) return null;
        var sku = await _skus.GetByIdAsync(row.SkuId, ct);
        return sku is null ? null : (sku, row.QtyMultiplier, row.Kind);
    }

    private async Task<Sku?> FirstAsync(
        System.Linq.Expressions.Expression<Func<Sku, bool>> predicate, CancellationToken ct)
        => (await _skus.ListAsync(predicate, new PaginationParams(1, 1), ct))
            .Items.FirstOrDefault();

    private static Result<BarcodeLookupResponse> Found(Sku sku, string kind) =>
        Result<BarcodeLookupResponse>.Success(new BarcodeLookupResponse(
            SkuResponse.From(sku), kind, null, null, null));
}

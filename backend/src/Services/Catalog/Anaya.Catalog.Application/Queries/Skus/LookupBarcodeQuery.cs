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
    decimal? Quantity, decimal? EmbeddedPrice, string? EmbeddedKind)
{
    public const string Barcode = "BARCODE";
    public const string Plu = "PLU";
    public const string Embedded = "EMBEDDED";
    public const string SkuCode = "SKU_CODE";
}

public sealed record LookupBarcodeQuery(string Code) : IQuery<BarcodeLookupResponse>;

public sealed class LookupBarcodeQueryValidator : AbstractValidator<LookupBarcodeQuery>
{
    public LookupBarcodeQueryValidator() =>
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
}

public sealed class LookupBarcodeQueryHandler
    : IRequestHandler<LookupBarcodeQuery, Result<BarcodeLookupResponse>>
{
    private readonly ISkuRepository _skus;
    public LookupBarcodeQueryHandler(ISkuRepository skus) => _skus = skus;

    public async Task<Result<BarcodeLookupResponse>> Handle(LookupBarcodeQuery query,
        CancellationToken ct)
    {
        var code = query.Code.Trim();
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

    private async Task<Sku?> FirstAsync(
        System.Linq.Expressions.Expression<Func<Sku, bool>> predicate, CancellationToken ct)
        => (await _skus.ListAsync(predicate, new PaginationParams(1, 1), ct))
            .Items.FirstOrDefault();

    private static Result<BarcodeLookupResponse> Found(Sku sku, string kind) =>
        Result<BarcodeLookupResponse>.Success(new BarcodeLookupResponse(
            SkuResponse.From(sku), kind, null, null, null));
}

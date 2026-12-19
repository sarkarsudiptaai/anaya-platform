using Anaya.Catalog.Application.Queries.Skus;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>Slice 4 S-E2.13: exact barcode/PLU lookup at catalogue scale +
/// embedded weight/price parsing + not-found manager flow.</summary>
public sealed class BarcodeLookupTests
{
    private static Sku MakeSku(string code, string? barcode, string? plu) =>
        Sku.Create(code, code + " name", Guid.NewGuid(), null, Guid.NewGuid(),
            "BUY", null, barcode, plu).Value!;

    [Fact]
    public async Task Lookup_BarcodeBeyondFirst100Skus_Resolves()
    {
        var store = new List<Sku>();
        for (var i = 0; i < 150; i++)
            store.Add(MakeSku($"SKU-{i:D3}", $"8900000000{i:D3}", null));
        var target = MakeSku("SKU-TARGET", "8909999999999", "777");
        store.Add(target);
        var handler = new LookupBarcodeQueryHandler(new FakeSkuRepository(store));

        var byBarcode = await handler.Handle(
            new LookupBarcodeQuery("8909999999999"), CancellationToken.None);
        byBarcode.IsSuccess.Should().BeTrue();
        byBarcode.Value!.Sku.Id.Should().Be(target.Id);
        byBarcode.Value.MatchKind.Should().Be(BarcodeLookupResponse.Barcode);

        var byPlu = await handler.Handle(
            new LookupBarcodeQuery("777"), CancellationToken.None);
        byPlu.IsSuccess.Should().BeTrue();
        byPlu.Value!.MatchKind.Should().Be(BarcodeLookupResponse.Plu);
    }

    [Fact]
    public async Task Lookup_EmbeddedWeightAndPrice_DecodeQtyAndPrice()
    {
        var sku = MakeSku("SKU-BANANA", null, "101");
        var handler = new LookupBarcodeQueryHandler(
            new FakeSkuRepository(new List<Sku> { sku }));

        var weighed = BarcodeParser.BuildEmbedded("21", "00101", 1250); // 1.250 kg
        var weightResult = await handler.Handle(
            new LookupBarcodeQuery(weighed), CancellationToken.None);
        weightResult.IsSuccess.Should().BeTrue();
        weightResult.Value!.MatchKind.Should().Be(BarcodeLookupResponse.Embedded);
        weightResult.Value.Quantity.Should().Be(1.250m);
        weightResult.Value.EmbeddedKind.Should().Be(EmbeddedBarcode.Weight);

        var priced = BarcodeParser.BuildEmbedded("22", "00101", 49900); // ₹499.00
        var priceResult = await handler.Handle(
            new LookupBarcodeQuery(priced), CancellationToken.None);
        priceResult.IsSuccess.Should().BeTrue();
        priceResult.Value!.EmbeddedPrice.Should().Be(499.00m);
        priceResult.Value.EmbeddedKind.Should().Be(EmbeddedBarcode.Price);
    }

    [Fact]
    public void Parser_RejectsBadCheckDigitAndNonVariableMeasure()
    {
        var good = BarcodeParser.BuildEmbedded("21", "00101", 500);
        BarcodeParser.TryParseEmbedded(good, out _).Should().BeTrue();
        var bad = good[..12] + (good[12] == '0' ? '1' : '0');
        BarcodeParser.TryParseEmbedded(bad, out _).Should().BeFalse();
        BarcodeParser.TryParseEmbedded("8901234567890", out _).Should().BeFalse();
        BarcodeParser.TryParseEmbedded("101", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Lookup_NotFound_ReturnsManagerFlow()
    {
        var handler = new LookupBarcodeQueryHandler(
            new FakeSkuRepository(new List<Sku>()));
        var result = await handler.Handle(
            new LookupBarcodeQuery("0000000000000"), CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        result.Error.Message.Should().Contain("Manager flow");
    }
}

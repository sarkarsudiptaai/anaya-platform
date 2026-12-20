using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Skus;
using Anaya.Catalog.Application.Queries.Skus;
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>Slice 7 S-E6.2: barcode register (pack multiplier, tenant
/// uniqueness) + GS1 element-string parsing/lookup.</summary>
public sealed class Slice7BarcodeTests
{
    private sealed class FakeBarcodes : InMemoryRepository<SkuBarcode>,
        ISkuBarcodeRepository
    {
        public FakeBarcodes(List<SkuBarcode> store) : base(store) { }
    }

    private static Sku MakeSku(string code, string? barcode) =>
        Sku.Create(code, code + " name", Guid.NewGuid(), null, Guid.NewGuid(),
            "BUY", null, barcode).Value!;

    [Fact]
    public async Task PackBarcode_ResolvesWithBaseUnitMultiplier()
    {
        var sku = MakeSku("SKU-RICE", "8901111111111");
        var skus = new FakeSkuRepository(new List<Sku> { sku });
        var barcodes = new FakeBarcodes(new List<SkuBarcode>());
        var add = await new AddSkuBarcodeCommandHandler(skus, barcodes,
            new FakeUnitOfWork()).Handle(new AddSkuBarcodeCommand(sku.Id,
            new CreateSkuBarcodeRequest("8902222222222", "PACK", 12m, "CASE")),
            CancellationToken.None);
        add.IsSuccess.Should().BeTrue(add.Error?.Message);

        var lookup = await new LookupBarcodeQueryHandler(skus, barcodes)
            .Handle(new LookupBarcodeQuery("8902222222222"),
                CancellationToken.None);
        lookup.IsSuccess.Should().BeTrue();
        lookup.Value!.Sku.Id.Should().Be(sku.Id);
        lookup.Value.MatchKind.Should().Be(BarcodeLookupResponse.Register);
        lookup.Value.QtyMultiplier.Should().Be(12m);
        lookup.Value.BarcodeKind.Should().Be("PACK");
    }

    [Fact]
    public async Task DuplicateBarcodeAcrossSkus_Rejected()
    {
        var a = MakeSku("SKU-A", "8901111111111");
        var b = MakeSku("SKU-B", "8903333333333");
        var skus = new FakeSkuRepository(new List<Sku> { a, b });
        var barcodes = new FakeBarcodes(new List<SkuBarcode>());
        var handler = new AddSkuBarcodeCommandHandler(skus, barcodes,
            new FakeUnitOfWork());
        var first = await handler.Handle(new AddSkuBarcodeCommand(a.Id,
            new CreateSkuBarcodeRequest("8904444444444", "ALIAS", 1m, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        var duplicate = await handler.Handle(new AddSkuBarcodeCommand(b.Id,
            new CreateSkuBarcodeRequest("8904444444444", "ALIAS", 1m, null)),
            CancellationToken.None);
        duplicate.IsFailure.Should().BeTrue();
        // Shadowing another SKU's primary barcode is also refused.
        var shadow = await handler.Handle(new AddSkuBarcodeCommand(b.Id,
            new CreateSkuBarcodeRequest("8901111111111", "ALIAS", 1m, null)),
            CancellationToken.None);
        shadow.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Gs1_ParsesGtinLotExpirySerialWeight()
    {
        Gs1Parser.TryParse(
            "(01)08901111111111(10)LOT42(17)270131(21)SER9",
            out var parsed).Should().BeTrue();
        parsed!.Gtin.Should().Be("08901111111111");
        parsed.BatchLot.Should().Be("LOT42");
        parsed.ExpiryDate.Should().Be(new DateOnly(2027, 1, 31));
        parsed.Serial.Should().Be("SER9");
        Gs1Parser.GtinToEan13(parsed.Gtin).Should().Be("8901111111111");

        // Raw form with FNC1 separator + net weight (3103 = kg, 3 decimals).
        Gs1Parser.TryParse("01089011111111113103001250\u001d10LOT7",
            out var raw).Should().BeTrue();
        raw!.NetWeightKg.Should().Be(1.250m);
        raw.BatchLot.Should().Be("LOT7");
        Gs1Parser.TryParse("not-a-barcode", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Gs1Lookup_ReturnsLotAndExpiryForBatchCapture()
    {
        var sku = MakeSku("SKU-MILK", "8901111111111");
        var handler = new LookupBarcodeQueryHandler(
            new FakeSkuRepository(new List<Sku> { sku }),
            new FakeBarcodes(new List<SkuBarcode>()));
        var result = await handler.Handle(new LookupBarcodeQuery(
            "(01)08901111111111(10)LOT42(17)270131"), CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.MatchKind.Should().Be(BarcodeLookupResponse.Gs1);
        result.Value.Gs1BatchLot.Should().Be("LOT42");
        result.Value.Gs1ExpiryDate.Should().Be(new DateOnly(2027, 1, 31));
    }

    [Fact]
    public void PrimaryBarcode_MultiplierMustBeOne()
    {
        SkuBarcode.Create(Guid.NewGuid(), "8905555555555", "PRIMARY", 6m, null)
            .IsFailure.Should().BeTrue();
        SkuBarcode.Create(Guid.NewGuid(), "8905555555555", "PACK", 6m, "CASE")
            .IsSuccess.Should().BeTrue();
    }
}

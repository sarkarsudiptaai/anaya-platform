using Anaya.Catalog.Application;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>PROV-2: default UoM + GST slab seeding for a new tenant.</summary>
public sealed class TenantDefaultsSeederTests
{
    private static (TenantDefaultsSeeder Seeder, FakeDatabase Db, FakeUnitOfWork Uow, RecordingOutboxWriter Outbox) Build()
    {
        var db = new FakeDatabase();
        var uow = new FakeUnitOfWork();
        var outbox = new RecordingOutboxWriter();
        var seeder = new TenantDefaultsSeeder(
            new FakeUomRepository(db.Uoms), new FakeTaxSlabRepository(db.TaxSlabs),
            uow, outbox, new FixedTenantProvider(Guid.NewGuid()));
        return (seeder, db, uow, outbox);
    }

    [Fact]
    public async Task Seed_CreatesDefaultUomsAndGstSlabs_WithOutboxEvents()
    {
        var (seeder, db, uow, outbox) = Build();

        var result = await seeder.SeedAsync();

        Assert.Equal(
            new[] { "PCS", "KG", "LTR" },
            db.Uoms.Select(u => u.Code).OrderBy(c => c).OrderBy(c => Array.IndexOf(new[] { "PCS", "KG", "LTR" }, c)));
        Assert.All(db.Uoms, u => Assert.True(u.IsBase));
        Assert.Equal(5, db.TaxSlabs.Count);
        var gst18 = db.TaxSlabs.Single(t => t.Code == "GST-18");
        Assert.Equal(9m, gst18.CgstRate);
        Assert.Equal(9m, gst18.SgstRate);
        Assert.Equal(18m, gst18.IgstRate);
        Assert.Equal(8, result.Created.Count);
        Assert.Empty(result.AlreadyPresent);
        Assert.Equal(8, outbox.Written.Count);
        Assert.Equal(1, uow.SaveChangesCalls);
    }

    [Fact]
    public async Task Seed_SecondRun_IsNoOp()
    {
        var (seeder, db, uow, outbox) = Build();
        await seeder.SeedAsync();

        var second = await seeder.SeedAsync();

        Assert.Empty(second.Created);
        Assert.Equal(8, second.AlreadyPresent.Count);
        Assert.Equal(3, db.Uoms.Count);
        Assert.Equal(5, db.TaxSlabs.Count);
        Assert.Equal(8, outbox.Written.Count);
        Assert.Equal(1, uow.SaveChangesCalls);
    }

    [Fact]
    public async Task Seed_ExistingCustomisedSlab_IsLeftUntouched()
    {
        var (seeder, db, _, _) = Build();
        db.TaxSlabs.Add(TaxSlab.Create("GST-18", 9m, 9m, 18m, null, null).Value!);
        db.Uoms.Add(Uom.Create("PCS", "Pieces (custom)", true, null, null).Value!);

        var result = await seeder.SeedAsync();

        Assert.Contains("tax-slab:GST-18", result.AlreadyPresent);
        Assert.Contains("uom:PCS", result.AlreadyPresent);
        Assert.Equal("Pieces (custom)", db.Uoms.Single(u => u.Code == "PCS").Name);
        Assert.Equal(6, result.Created.Count);
    }
}

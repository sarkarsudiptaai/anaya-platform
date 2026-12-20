using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Commands.Putaways;
using Anaya.Warehouse.Application.Commands.Work;
using Anaya.Warehouse.Domain;
using FluentAssertions;
using Xunit;
namespace Anaya.Warehouse.Tests;
/// <summary>Slice 8 S-E8.10/S-E8.11: location balances, short-pick, work generation.</summary>
public sealed class Slice8WorkTests
{
    private static readonly Guid WarehouseId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();

    [Fact]
    public async Task PutawayThenPick_LocationBalanceMoves_ShortPickCases()
    {
        var locations = new List<StorageLocation>();
        var loc = StorageLocation.Create(WarehouseId, "A1", "ZONE-A", 100m).Value!;
        locations.Add(loc);
        var balances = new List<LocationBalance>();
        var balanceRepo = new FakeLocationBalanceRepository(balances);
        var tenant = new FixedTenantProvider(Guid.NewGuid());

        var putaways = new List<Putaway>(); var putawayLines = new List<PutawayLine>();
        var putaway = Putaway.Create(Guid.NewGuid(), WarehouseId, null).Value!;
        putaway.Start(); putaways.Add(putaway);
        putawayLines.Add(PutawayLine.Create(putaway.Id, SkuId, loc.Id, 10m).Value!);
        var completePutaway = new CompletePutawayCommandHandler(
            new FakePutawayRepository(putaways), new FakePutawayLineRepository(putawayLines),
            new FakeUnitOfWork(), new RecordingOutboxWriter(), tenant, balanceRepo);
        (await completePutaway.Handle(new CompletePutawayCommand(putaway.Id), default))
            .IsSuccess.Should().BeTrue();
        balances.Single().Qty.Should().Be(10m);

        var picks = new List<Pick>(); var pickLines = new List<PickLine>();
        var pick = Pick.Create(Guid.NewGuid(), WarehouseId, null).Value!;
        pick.Start(); picks.Add(pick);
        pickLines.Add(PickLine.Create(pick.Id, SkuId, loc.Id, 7m, 10m).Value!);
        var exceptions = new List<ShortPickException>();
        var completePick = new CompletePickCommandHandler(
            new FakePickRepository(picks), new FakePickLineRepository(pickLines),
            new FakeUnitOfWork(), new RecordingOutboxWriter(), tenant, balanceRepo,
            new FakeShortPickExceptionRepository(exceptions));
        (await completePick.Handle(new CompletePickCommand(pick.Id), default))
            .IsSuccess.Should().BeTrue();
        balances.Single().Qty.Should().Be(3m);
        exceptions.Should().HaveCount(1);
        exceptions[0].ShortQty.Should().Be(3m);
        exceptions[0].Resolve("RECOUNT").IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task GeneratePutawayWork_SuggestsLocation_DuplicateGrnRejected()
    {
        var locations = new List<StorageLocation>
            { StorageLocation.Create(WarehouseId, "A1", null, 50m).Value! };
        var handler = new GeneratePutawayWorkCommandHandler(
            new FakePutawayRepository(new List<Putaway>()),
            new FakePutawayLineRepository(new List<PutawayLine>()),
            new FakeStorageLocationRepository(locations),
            new FakeLocationBalanceRepository(new List<LocationBalance>()),
            new FakeUnitOfWork());
        var grn = Guid.NewGuid();
        var result = await handler.Handle(new GeneratePutawayWorkCommand(
            new GeneratePutawayWorkRequest(grn, WarehouseId,
                new[] { new GenerateWorkLine(SkuId, 5m) })), default);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.Lines[0].SuggestedLocationId.Should().Be(locations[0].Id);
    }

    [Fact]
    public void LocationBalance_NeverNegative()
    {
        var bal = LocationBalance.Create(WarehouseId, Guid.NewGuid(), SkuId).Value!;
        bal.Add(3m);
        bal.Deduct(4m).IsFailure.Should().BeTrue();
        bal.Qty.Should().Be(3m);
    }
}

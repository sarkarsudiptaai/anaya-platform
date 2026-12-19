using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Consumers;
using Anaya.Pos.Application.Queries.Devices;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Slice 4 master sync + device provisioning (S-E3.1–S-E3.5, S-E2.11
/// remainder): enrolment lifecycle, day-open/sale enforcement, versioned
/// delta + ack + stale, assortment block/recall, propagation cascade,
/// fleet health.
/// </summary>
public sealed class Slice4DeviceSyncTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid PriceListId = Guid.NewGuid();
    private static readonly Guid AdminId = Guid.NewGuid();

    private static PosActor Admin => PosActor.Unrestricted(AdminId,
        "pos.device.read", "pos.device.manage", "pos.day.open", "pos.sell");

    internal sealed class FakeDevices : InMemoryRepository<EnrolledDevice>, IDeviceRepository { }
    internal sealed class FakeAssortment : InMemoryRepository<StoreAssortment>,
        IStoreAssortmentRepository { }
    internal sealed class FakeAssignments : InMemoryRepository<StorePriceListAssignment>,
        IStorePriceListAssignmentRepository { }

    internal sealed class FakePack : IMasterPackRepository
    {
        public List<MasterPackItem> Items { get; } = new();
        public List<MasterChange> Changes { get; } = new();
        public List<DeviceSyncAck> Acks { get; } = new();
        private long _nextVersion;

        public Task<MasterPackItem?> GetItemAsync(string scopeKey, string entityType,
            Guid entityId, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(i => i.ScopeKey == scopeKey
                && i.EntityType == entityType && i.EntityId == entityId));

        public void AddItem(MasterPackItem item) => Items.Add(item);

        public void AddChange(MasterChange change)
        {
            // Mirror the DB identity sequence.
            typeof(MasterChange).GetProperty(nameof(MasterChange.PackVersion))!
                .GetSetMethod(nonPublic: true)!.Invoke(change, new object[] { ++_nextVersion });
            Changes.Add(change);
        }

        public void AddAck(DeviceSyncAck ack) => Acks.Add(ack);

        public Task<long> LatestVersionAsync(CancellationToken ct = default) =>
            Task.FromResult(Changes.Count == 0 ? 0L : Changes.Max(c => c.PackVersion));

        public Task<IReadOnlyList<MasterPackItem>> SnapshotItemsAsync(
            IReadOnlyCollection<string> scopeKeys, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MasterPackItem>>(
                Items.Where(i => scopeKeys.Contains(i.ScopeKey)).ToList());

        public Task<IReadOnlyList<MasterChange>> ChangesSinceAsync(
            IReadOnlyCollection<string> scopeKeys, long sinceVersion, int limit,
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MasterChange>>(Changes
                .Where(c => scopeKeys.Contains(c.ScopeKey) && c.PackVersion > sinceVersion)
                .OrderBy(c => c.PackVersion).Take(limit).ToList());

        public Task<MasterPackItem?> GetSkuItemAsync(Guid skuId, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(i => i.ScopeKey == "ALL"
                && i.EntityType == MasterPackItem.Sku && i.EntityId == skuId));

        public Task<MasterPackItem?> GetPriceItemAsync(Guid priceListId, Guid skuId,
            CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(
                i => i.ScopeKey == MasterPackItem.PriceListScope(priceListId)
                    && i.EntityType == MasterPackItem.Price && i.EntityId == skuId));

        public Task<IReadOnlyList<MasterPackItem>> ListItemsAsync(string scopeKey,
            string entityType, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MasterPackItem>>(Items
                .Where(i => i.ScopeKey == scopeKey && i.EntityType == entityType)
                .ToList());
    }

    private sealed class World
    {
        public FakeDevices Devices { get; } = new();
        public FakeAssortment Assortment { get; } = new();
        public FakeAssignments Assignments { get; } = new();
        public FakePack Pack { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public FakeInboxStore Inbox { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeDaySessionRepository Sessions { get; } = new(new List<DaySession>());
        public FakeSaleRepository Sales { get; } = new(new List<Sale>(), new List<SalePayment>());
        public FakeSaleLineRepository Lines { get; } = new(new List<SaleLine>());

        public World()
        {
            Uow.RegisterFlush(Devices.Flush);
            Uow.RegisterFlush(Assortment.Flush);
            Uow.RegisterFlush(Assignments.Flush);
            Uow.RegisterFlush(Inbox.Flush);
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
        }

        public async Task<(Guid DeviceId, string Credential)> EnrolledTillAsync()
        {
            var created = await new CreateDeviceCommandHandler(Devices, Uow).Handle(
                new CreateDeviceCommand(new CreateDeviceRequest(
                    StoreId, TillId, "TILL", "TILL-01", "Counter till"), Admin),
                CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
            var enrolled = await new EnrolDeviceCommandHandler(Devices, Uow, Assignments)
                .Handle(new EnrolDeviceCommand(new EnrolDeviceRequest(
                    "TILL-01", created.Value!.EnrolmentCode, "1.0.0", "web")),
                    CancellationToken.None);
            enrolled.IsSuccess.Should().BeTrue();
            return (enrolled.Value!.Device.Id, enrolled.Value.DeviceCredential);
        }
    }

    [Fact]
    public async Task Enrolment_CodeBurned_CredentialHashed_WrongCodeRejected()
    {
        var world = new World();
        var created = await new CreateDeviceCommandHandler(world.Devices, world.Uow).Handle(
            new CreateDeviceCommand(new CreateDeviceRequest(
                StoreId, TillId, "HANDHELD", "HH-01", "Stock handheld"), Admin),
            CancellationToken.None);
        created.IsSuccess.Should().BeTrue();
        var device = world.Devices.Items.Single();
        device.Status.Should().Be(EnrolledDevice.Pending);
        device.EnrolmentCodeHash.Should().NotBe(created.Value!.EnrolmentCode);

        var wrong = await new EnrolDeviceCommandHandler(world.Devices, world.Uow).Handle(
            new EnrolDeviceCommand(new EnrolDeviceRequest("HH-01", "WRONGCODE")),
            CancellationToken.None);
        wrong.IsFailure.Should().BeTrue();
        wrong.Error!.Code.Should().Be("unauthorized");

        var enrolled = await new EnrolDeviceCommandHandler(world.Devices, world.Uow).Handle(
            new EnrolDeviceCommand(new EnrolDeviceRequest(
                "HH-01", created.Value.EnrolmentCode)), CancellationToken.None);
        enrolled.IsSuccess.Should().BeTrue();
        device.Status.Should().Be(EnrolledDevice.Active);
        device.EnrolmentCodeHash.Should().BeNull();
        device.CredentialHash.Should().NotBe(enrolled.Value!.DeviceCredential);

        // Code reuse fails: no longer pending.
        var reuse = await new EnrolDeviceCommandHandler(world.Devices, world.Uow).Handle(
            new EnrolDeviceCommand(new EnrolDeviceRequest(
                "HH-01", created.Value.EnrolmentCode)), CancellationToken.None);
        reuse.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task DayOpen_UnenrolledTillBlocked_EnrolledOpens_RevokedBlocked()
    {
        var world = new World();
        var open = new OpenDaySessionCommandHandler(world.Sessions, world.Uow, world.Outbox,
            new FixedTenantProvider(Guid.NewGuid()), devices: world.Devices);
        var blocked = await open.Handle(new OpenDaySessionCommand(
            new OpenDaySessionRequest(StoreId, TillId, 5000m), Admin), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("forbidden");

        var (deviceId, _) = await world.EnrolledTillAsync();
        var opened = await open.Handle(new OpenDaySessionCommand(
            new OpenDaySessionRequest(StoreId, TillId, 5000m), Admin), CancellationToken.None);
        opened.IsSuccess.Should().BeTrue();

        await new RevokeDeviceCommandHandler(world.Devices, world.Uow).Handle(
            new RevokeDeviceCommand(deviceId, new RevokeDeviceRequest("lost"), Admin),
            CancellationToken.None);
        var sale = await new CreateSaleCommandHandler(world.Sales, world.Sessions,
            world.Uow, world.Devices).Handle(new CreateSaleCommand(
                new CreateSaleRequest("INV-1", StoreId, TillId, opened.Value!.Id, null,
                    false, "key-1"), Admin), CancellationToken.None);
        sale.IsFailure.Should().BeTrue();
        sale.Error!.Code.Should().Be("forbidden");
    }

    [Fact]
    public async Task Propagation_PriceChange_DeltaAckStale_DeactivationCascade()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var tenantId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var propagation = new MasterPropagationHandler(world.Inbox, world.Pack, world.Uow);
        var now = DateTimeOffset.UtcNow;

        await propagation.HandleAsync(new CatalogSkuCreated(tenantId, skuId, "SKU-1",
            "Rice 5kg", now, Barcode: "8901234567890", PluCode: "101", IsActive: true));
        await propagation.HandleAsync(new PricingPriceChanged(tenantId, skuId, PriceListId,
            null, 499m, now, Mrp: 550m, ValidFrom: new DateOnly(2026, 12, 19)));
        // Redelivery is a no-op.
        await propagation.HandleAsync(new CatalogSkuCreated(tenantId, skuId, "SKU-1",
            "Rice 5kg", now, Barcode: "8901234567890", PluCode: "101", IsActive: true));
        world.Pack.Changes.Should().HaveCount(2);

        // Store price-list assignment selects the price scope for the device.
        await new AssignStorePriceListCommandHandler(world.Assignments, world.Pack, world.Uow)
            .Handle(new AssignStorePriceListCommand(
                new AssignStorePriceListRequest(StoreId, PriceListId), Admin),
                CancellationToken.None);

        var snapshot = await new PullSnapshotCommandHandler(world.Devices, world.Pack,
            world.Assignments).Handle(new PullSnapshotCommand(deviceId, credential),
                CancellationToken.None);
        snapshot.IsSuccess.Should().BeTrue();
        snapshot.Value!.EffectivePriceListId.Should().Be(PriceListId);
        snapshot.Value.Entries.Should().Contain(e => e.EntityType == MasterPackItem.Sku);
        snapshot.Value.Entries.Should().Contain(e => e.EntityType == MasterPackItem.Price);
        var checkpoint = snapshot.Value.CheckpointVersion;

        var ack = await new AckPackCommandHandler(world.Devices, world.Pack, world.Uow)
            .Handle(new AckPackCommand(deviceId, credential,
                new AckPackRequest(checkpoint, "sha256:abc")), CancellationToken.None);
        ack.IsSuccess.Should().BeTrue();
        ack.Value!.IsStale.Should().BeFalse();
        world.Pack.Acks.Should().ContainSingle(a => a.PackVersion == checkpoint);

        // Acking beyond latest / backwards is rejected.
        var tooFar = await new AckPackCommandHandler(world.Devices, world.Pack, world.Uow)
            .Handle(new AckPackCommand(deviceId, credential,
                new AckPackRequest(checkpoint + 10)), CancellationToken.None);
        tooFar.IsFailure.Should().BeTrue();

        // Deactivation cascades as a forced tombstone in the delta.
        await propagation.HandleAsync(new CatalogSkuUpdated(tenantId, skuId, "SKU-1",
            now.AddMinutes(1), Name: "Rice 5kg", IsActive: false));
        var delta = await new PullDeltaCommandHandler(world.Devices, world.Pack,
            world.Assignments).Handle(new PullDeltaCommand(deviceId, credential, checkpoint),
                CancellationToken.None);
        delta.IsSuccess.Should().BeTrue();
        delta.Value!.HasForcedChanges.Should().BeTrue();
        delta.Value.Entries.Should().ContainSingle(e =>
            e.Operation == MasterChange.Block && !e.IsSellable);

        // Wrong credential cannot pull.
        var denied = await new PullDeltaCommandHandler(world.Devices, world.Pack)
            .Handle(new PullDeltaCommand(deviceId, "wrong", 0), CancellationToken.None);
        denied.IsFailure.Should().BeTrue();
        denied.Error!.Code.Should().Be("unauthorized");
    }

    [Fact]
    public async Task Assortment_RecallBlocksSaleLine_DelistedExcludedFromSnapshot()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var skuId = Guid.NewGuid();
        var otherSku = Guid.NewGuid();
        var setAssortment = new SetAssortmentCommandHandler(world.Assortment, world.Pack,
            world.Uow);
        await setAssortment.Handle(new SetAssortmentCommand(
            new SetAssortmentRequest(StoreId, skuId, "LISTED"), Admin), CancellationToken.None);
        await setAssortment.Handle(new SetAssortmentCommand(
            new SetAssortmentRequest(StoreId, otherSku, "DELISTED"), Admin),
            CancellationToken.None);

        var session = DaySession.Create(StoreId, TillId, AdminId, 5000m).Value!;
        world.Sessions.Seed(session);
        var sale = Sale.Create("INV-2", StoreId, TillId, session.Id, null, false, "key-2")
            .Value!;
        world.Sales.Seed(sale);
        // Slice 6 money authority: listed SKU also needs pack price + HSN.
        world.Assignments.Seed(StorePriceListAssignment.Create(StoreId,
            PriceListId, null).Value!);
        world.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Sku,
            skuId, skuId,
            $$"""{"skuId":"{{skuId}}","hsnCode":"1006","isActive":true}""",
            true, false));
        world.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Hsn,
            Guid.NewGuid(), null, """{"hsnCode":"1006","gstRate":5}""",
            true, false));
        world.Pack.Items.Add(MasterPackItem.Create(
            MasterPackItem.PriceListScope(PriceListId), MasterPackItem.Price,
            skuId, skuId,
            $$"""{"skuId":"{{skuId}}","sellingPrice":100}""", true, false));
        var addLine = new AddSaleLineCommandHandler(world.Sales, world.Lines, world.Uow,
            world.Assortment, world.Pack, world.Assignments);

        var unlisted = await addLine.Handle(new AddSaleLineCommand(sale.Id,
            new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, 0m, null)),
            CancellationToken.None);
        unlisted.IsFailure.Should().BeTrue();

        var listed = await addLine.Handle(new AddSaleLineCommand(sale.Id,
            new AddSaleLineRequest(skuId, 1m, 100m, 0m, 0m, null), Admin),
            CancellationToken.None);
        listed.IsSuccess.Should().BeTrue();

        await setAssortment.Handle(new SetAssortmentCommand(
            new SetAssortmentRequest(StoreId, skuId, "RECALLED", "Batch contamination"),
            Admin), CancellationToken.None);
        var recalled = await addLine.Handle(new AddSaleLineCommand(sale.Id,
            new AddSaleLineRequest(skuId, 1m, 100m, 0m, 0m, null)), CancellationToken.None);
        recalled.IsFailure.Should().BeTrue();
        recalled.Error!.Message.Should().Contain("RECALLED");

        var snapshot = await new PullSnapshotCommandHandler(world.Devices, world.Pack)
            .Handle(new PullSnapshotCommand(deviceId, credential), CancellationToken.None);
        snapshot.Value!.Entries.Should().NotContain(e => e.SkuId == otherSku);
        snapshot.Value.Entries.Should().Contain(e => e.SkuId == skuId && e.IsForced);
        snapshot.Value.HasForcedChanges.Should().BeTrue();
    }

    [Fact]
    public async Task FleetHealth_OnlineLagStaleQueueAndLastZ()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var tenantId = Guid.NewGuid();
        var propagation = new MasterPropagationHandler(world.Inbox, world.Pack, world.Uow);
        await propagation.HandleAsync(new CatalogCategoryCreated(tenantId, Guid.NewGuid(),
            "GROCERY", "Grocery", DateTimeOffset.UtcNow));

        await new HeartbeatCommandHandler(world.Devices, world.Uow).Handle(
            new HeartbeatCommand(deviceId, credential, new HeartbeatRequest(
                "1.0.1", QueueDepth: 3, OldestQueuedAt: DateTimeOffset.UtcNow.AddDays(-2),
                QueuedValue: 1250m, PrinterStatus: "OK")), CancellationToken.None);

        var closed = DaySession.Create(StoreId, TillId, AdminId, 5000m).Value!;
        closed.Close(6000m, 6000m, AdminId);
        world.Sessions.Seed(closed);

        var fleet = await new FleetHealthQueryHandler(world.Devices, world.Pack,
            world.Sessions, world.Assignments).Handle(
                new FleetHealthQuery(StoreId, Admin), CancellationToken.None);
        fleet.IsSuccess.Should().BeTrue();
        var row = fleet.Value!.Single();
        row.IsOnline.Should().BeTrue();
        row.SyncLagVersions.Should().Be(1);
        row.IsStale.Should().BeTrue(); // never acked + un-acked change exists
        row.Device.QueueDepth.Should().Be(3);
        row.Device.QueuedValue.Should().Be(1250m);
        row.Device.PrinterStatus.Should().Be("OK");
        row.LastClosedDayAt.Should().NotBeNull();
    }
}

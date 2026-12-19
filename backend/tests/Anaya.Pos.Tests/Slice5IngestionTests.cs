using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Commands.Ingestion;
using Anaya.Pos.Application.Commands.SyncConflicts;
using Anaya.Pos.Application.Consumers;
using Anaya.Pos.Application.Queries.Devices;
using Anaya.Pos.Application.Queries.Ingestion;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Slice 5 offline ingestion (S-E4.2/S-E4.3/S-E4.5/S-E4.6): atomic batch
/// ingest with per-document ack/reject, duplicate detection beyond the
/// idempotency key, executed conflict policy (charged price stands,
/// masters server-wins, late sale never rewrites a closed day, oversell
/// exception), resolution that reverses/reposts, real fleet queue figures.
/// </summary>
public sealed class Slice5IngestionTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid PriceListId = Guid.NewGuid();
    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly Guid CashierId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();

    private static PosActor Admin => PosActor.Unrestricted(AdminId,
        "pos.device.read", "pos.device.manage", "pos.sync.resolve");
    private static PosActor Manager => PosActor.Unrestricted(ManagerId,
        "pos.sync.resolve", "pos.void.approve");
    private static PosActor Approver => PosActor.Unrestricted(Guid.NewGuid(),
        "pos.void.approve");

    private sealed class FakeIngestions : InMemoryRepository<OfflineIngestion>,
        IOfflineIngestionRepository
    {
        private readonly List<SyncConflict> _conflicts;
        public FakeIngestions(List<SyncConflict> conflicts) => _conflicts = conflicts;

        public Task<IReadOnlyList<IngestionDeviceSummary>> SummariesAsync(
            IReadOnlyCollection<Guid> deviceIds, CancellationToken ct = default)
        {
            IReadOnlyList<IngestionDeviceSummary> rows = deviceIds.Select(id =>
            {
                var mine = Items.Where(i => i.DeviceId == id).ToList();
                var rejected = mine.Where(i => i.Status == OfflineIngestion.Rejected)
                    .ToList();
                var open = _conflicts.Where(c => c.DeviceId == id
                    && c.Status == SyncConflict.Open).ToList();
                var oldest = rejected.Select(i => (DateTimeOffset?)i.FirstReceivedAt)
                    .Concat(open.Select(c => (DateTimeOffset?)c.CreatedAt))
                    .Where(x => x.HasValue).Min();
                return new IngestionDeviceSummary(id,
                    mine.Count(i => i.Status == OfflineIngestion.Accepted),
                    rejected.Count, open.Count, oldest,
                    rejected.Sum(i => i.GrandTotal));
            }).ToList();
            return Task.FromResult(rows);
        }

        public Task<int> CountRejectedForSessionAsync(Guid daySessionId,
            CancellationToken ct = default) =>
            Task.FromResult(Items.Count(i =>
                i.ClaimedDaySessionId == daySessionId
                && i.Status == OfflineIngestion.Rejected));
    }

    private sealed class World
    {
        public Slice4DeviceSyncTests.FakeDevices Devices { get; } = new();
        public Slice4DeviceSyncTests.FakeAssortment Assortment { get; } = new();
        public Slice4DeviceSyncTests.FakeAssignments Assignments { get; } = new();
        public Slice4DeviceSyncTests.FakePack Pack { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public FakeInboxStore Inbox { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeDaySessionRepository Sessions { get; } = new(new List<DaySession>());
        public FakeSaleRepository Sales { get; }
        public FakeSaleLineRepository Lines { get; } = new(new List<SaleLine>());
        public FakeSalePaymentRepository Payments { get; } = new(new List<SalePayment>());
        public FakeSyncConflictRepository Conflicts { get; }
        public FakeVoidRepository Voids { get; } = new(new List<Domain.Void>());
        public FakePosAuditLogRepository Audit { get; } = new(new List<PosAuditLog>());
        public FakeIngestions Ingestions { get; }
        public Guid TenantId { get; } = Guid.NewGuid();

        public World()
        {
            var sales = new List<Sale>();
            var conflicts = new List<SyncConflict>();
            Sales = new FakeSaleRepository(sales, new List<SalePayment>());
            Conflicts = new FakeSyncConflictRepository(conflicts, sales);
            Ingestions = new FakeIngestions(conflicts);
            Uow.RegisterFlush(Devices.Flush);
            Uow.RegisterFlush(Assortment.Flush);
            Uow.RegisterFlush(Assignments.Flush);
            Uow.RegisterFlush(Inbox.Flush);
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Conflicts.Flush);
            Uow.RegisterFlush(Voids.Flush);
            Uow.RegisterFlush(Audit.Flush);
            Uow.RegisterFlush(Ingestions.Flush);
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

        public DaySession SeedOpenSession()
        {
            var session = DaySession.Create(StoreId, TillId, CashierId, 5000m).Value!;
            Sessions.Seed(session);
            return session;
        }

        public IngestOfflineBatchCommandHandler IngestHandler() => new(
            Devices, Ingestions, Sales, Lines, Payments, Sessions, Conflicts,
            Uow, Outbox, new FixedTenantProvider(TenantId), Assortment, Pack,
            Assignments, Audit);

        public ResolveSyncConflictCommandHandler ResolveHandler() => new(
            Conflicts, Uow, Audit, Sales, Lines, Voids, Sessions, Outbox,
            new FixedTenantProvider(TenantId));

        public async Task<IngestDocumentResult> IngestAsync(Guid deviceId,
            string credential, params IngestDocumentRequest[] documents)
        {
            var result = await IngestHandler().Handle(
                new IngestOfflineBatchCommand(deviceId, credential,
                    new IngestBatchRequest(documents)), CancellationToken.None);
            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            return result.Value!.Results.Single();
        }
    }

    private static IngestDocumentRequest SaleDoc(Guid sessionId, Guid skuId,
        long sequence = 1, decimal unitPrice = 100m, decimal taxRate = 0m,
        string invoice = "INV-OFF-1", Guid? clientDocumentId = null,
        decimal? stockSnapshot = null, DateTimeOffset? createdAt = null)
    {
        var total = unitPrice + Math.Round(unitPrice * taxRate / 100m, 2,
            MidpointRounding.AwayFromZero);
        return new IngestDocumentRequest("SALE",
            clientDocumentId ?? Guid.NewGuid(), sequence,
            $"idem-{invoice}", invoice, StoreId, TillId, sessionId, null,
            createdAt ?? DateTimeOffset.UtcNow, 7, CashierId, total,
            new[] { new IngestLineRequest(skuId, 1m, unitPrice, 0m, taxRate,
                null, stockSnapshot) },
            new[] { new IngestPaymentRequest("CASH", total, null, "CAPTURED") });
    }

    [Fact]
    public async Task IngestSale_AcceptedAtomically_ReplayIsDuplicateNoDoublePost()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        var doc = SaleDoc(session.Id, skuId);

        var ack = await world.IngestAsync(deviceId, credential, doc);
        ack.Outcome.Should().Be("ACCEPTED");
        ack.ServerSaleId.Should().NotBeNull();
        ack.InvoiceNumber.Should().Be("INV-OFF-1");
        var sale = world.Sales.Items.Single();
        sale.Status.Should().Be(Sale.Completed);
        sale.DeviceId.Should().Be(deviceId);
        sale.ClientDocumentId.Should().Be(doc.ClientDocumentId);
        sale.DaySessionId.Should().Be(session.Id);
        world.Lines.Items.Should().ContainSingle();
        world.Payments.Items.Should().ContainSingle();
        world.Outbox.Written.Count(w =>
            w.EventType == nameof(PosSaleCompleted)).Should().Be(1);
        world.Devices.Items.Single().LastIngestedSequence.Should().Be(1);

        var replay = await world.IngestAsync(deviceId, credential, doc);
        replay.Outcome.Should().Be("DUPLICATE");
        replay.ServerSaleId.Should().Be(sale.Id);
        world.Sales.Items.Should().ContainSingle();
        world.Payments.Items.Should().ContainSingle();
        world.Outbox.Written.Count(w =>
            w.EventType == nameof(PosSaleCompleted)).Should().Be(1);
        world.Ingestions.Items.Single().Attempts.Should().Be(2);

        // Wrong credential cannot ingest.
        var denied = await world.IngestHandler().Handle(
            new IngestOfflineBatchCommand(deviceId, "wrong",
                new IngestBatchRequest(new[] { SaleDoc(session.Id, skuId, 2,
                    invoice: "INV-OFF-2") })), CancellationToken.None);
        denied.IsFailure.Should().BeTrue();
        denied.Error!.Code.Should().Be("unauthorized");
    }

    [Fact]
    public async Task DuplicateWithDifferentPayload_RejectedAndConflicted()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var ack = await world.IngestAsync(deviceId, credential,
            SaleDoc(session.Id, skuId, clientDocumentId: clientId));
        ack.Outcome.Should().Be("ACCEPTED");

        var tampered = SaleDoc(session.Id, skuId, unitPrice: 1m,
            clientDocumentId: clientId);
        var rejected = await world.IngestAsync(deviceId, credential, tampered);
        rejected.Outcome.Should().Be("REJECTED");
        rejected.ReasonCode.Should().Be("DUPLICATE_MISMATCH");
        world.Sales.Items.Single().GrandTotal.Should().Be(100m);
        world.Conflicts.Items.Should().ContainSingle(c =>
            c.ConflictType == SyncConflict.DuplicateMismatch
            && c.Status == SyncConflict.Open);
        world.Outbox.Written.Should().Contain(w =>
            w.EventType == nameof(PosSyncConflictRaised));
    }

    [Fact]
    public async Task PriceTaxBlockedOversell_ConflictsChargedPriceStands()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        // Pack: SKU deactivated (tombstone), price now 120, HSN rate 18.
        world.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Sku,
            skuId, skuId,
            $"{{\"skuId\":\"{skuId}\",\"hsnCode\":\"1006\",\"isActive\":false}}",
            isSellable: false, isForced: true));
        world.Pack.Items.Add(MasterPackItem.Create(
            MasterPackItem.PriceListScope(PriceListId), MasterPackItem.Price,
            skuId, skuId,
            $"{{\"skuId\":\"{skuId}\",\"sellingPrice\":120}}", true, false));
        world.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Hsn,
            Guid.NewGuid(), null,
            "{\"hsnCode\":\"1006\",\"gstRate\":18}", true, false));
        await new AssignStorePriceListCommandHandler(world.Assignments,
            world.Pack, world.Uow).Handle(new AssignStorePriceListCommand(
                new AssignStorePriceListRequest(StoreId, PriceListId), Admin),
                CancellationToken.None);

        var ack = await world.IngestAsync(deviceId, credential,
            SaleDoc(session.Id, skuId, unitPrice: 100m, taxRate: 5m,
                stockSnapshot: 0m));
        ack.Outcome.Should().Be("ACCEPTED_WITH_CONFLICTS");
        ack.Conflicts.Select(c => c.ConflictType).Should().Contain(new[]
        {
            SyncConflict.PriceVariance, SyncConflict.TaxVariance,
            SyncConflict.BlockedSkuSold, SyncConflict.OversellRisk,
        });
        ack.LineOutcomes.Single().PriceOutcome.Should().Be("VARIANCE");
        ack.LineOutcomes.Single().PackPrice.Should().Be(120m);
        // Charged price stands: 100 + 5% tax, never repriced to pack.
        world.Sales.Items.Single().GrandTotal.Should().Be(105m);
        world.Conflicts.Items.Should().HaveCount(4);

        // Resolve price variance: executed action recorded.
        var priceConflict = world.Conflicts.Items.Single(c =>
            c.ConflictType == SyncConflict.PriceVariance);
        var resolved = await world.ResolveHandler().Handle(
            new ResolveSyncConflictCommand(priceConflict.Id,
                new ResolveSyncConflictRequest("Charged price stands."),
                Manager), CancellationToken.None);
        resolved.IsSuccess.Should().BeTrue();
        resolved.Value!.ExecutedAction.Should().Be(SyncConflict.AcceptChargedPrice);
        resolved.Value.ExecutedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task LateSale_ClosedDayUntouched_RepostExecutes()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var closed = world.SeedOpenSession();
        closed.Close(5000m, 5000m, CashierId);
        var skuId = Guid.NewGuid();

        var ack = await world.IngestAsync(deviceId, credential,
            SaleDoc(closed.Id, skuId));
        ack.Outcome.Should().Be("ACCEPTED_WITH_CONFLICTS");
        ack.Conflicts.Should().ContainSingle(c =>
            c.ConflictType == SyncConflict.LateClosedDay);
        var sale = world.Sales.Items.Single();
        sale.DaySessionId.Should().BeNull(); // closed Z untouched
        sale.BusinessDate.Should().Be(closed.BusinessDate);
        ack.BusinessDate.Should().Be(closed.BusinessDate);

        var open = world.SeedOpenSession();
        var conflict = world.Conflicts.Items.Single();
        var resolved = await world.ResolveHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("Reposted to today's open day.",
                    SyncConflict.RepostToSession, open.Id), Manager),
            CancellationToken.None);
        resolved.IsSuccess.Should().BeTrue(resolved.Error?.Message);
        sale.DaySessionId.Should().Be(open.Id);
        conflict.ExecutedAction.Should().Be(SyncConflict.RepostToSession);
    }

    [Fact]
    public async Task ReverseSaleResolution_VoidsWithApproverStepUp()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        await world.IngestAsync(deviceId, credential,
            SaleDoc(session.Id, skuId, stockSnapshot: 0m));
        var conflict = world.Conflicts.Items.Single(c =>
            c.ConflictType == SyncConflict.OversellRisk);

        var noApprover = await world.ResolveHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("Reverse it.",
                    SyncConflict.ReverseSale), Manager), CancellationToken.None);
        noApprover.IsFailure.Should().BeTrue();
        world.Sales.Items.Single().Status.Should().Be(Sale.Completed);

        var reversed = await world.ResolveHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("Oversell reversed.",
                    SyncConflict.ReverseSale), Manager, Approver),
            CancellationToken.None);
        reversed.IsSuccess.Should().BeTrue(reversed.Error?.Message);
        world.Sales.Items.Single().Status.Should().Be(Sale.Voided);
        world.Voids.Items.Should().ContainSingle();
        world.Outbox.Written.Should().Contain(w =>
            w.EventType == nameof(PosSaleVoided));
        conflict.ExecutedAction.Should().Be(SyncConflict.ReverseSale);
    }

    [Fact]
    public async Task Rejections_UndercoveredTotalMismatchDeviceMismatchSequence()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();

        var undercovered = SaleDoc(session.Id, skuId) with
        {
            Payments = new[] { new IngestPaymentRequest("CASH", 50m) },
        };
        var ack1 = await world.IngestAsync(deviceId, credential, undercovered);
        ack1.Outcome.Should().Be("REJECTED");
        ack1.ReasonCode.Should().Be("PAYMENT_UNDERCOVERED");

        var badTotal = SaleDoc(session.Id, skuId, sequence: 2,
            invoice: "INV-OFF-2") with { GrandTotal = 999m };
        var ack2 = await world.IngestAsync(deviceId, credential, badTotal);
        ack2.ReasonCode.Should().Be("TOTAL_MISMATCH");

        var wrongStore = SaleDoc(session.Id, skuId, sequence: 3,
            invoice: "INV-OFF-3") with { StoreId = Guid.NewGuid() };
        var ack3 = await world.IngestAsync(deviceId, credential, wrongStore);
        ack3.ReasonCode.Should().Be("DEVICE_MISMATCH");

        var reused = SaleDoc(session.Id, skuId, sequence: 3,
            invoice: "INV-OFF-4");
        var ack4 = await world.IngestAsync(deviceId, credential, reused);
        ack4.ReasonCode.Should().Be("SEQUENCE_REUSED");

        world.Sales.Items.Should().BeEmpty();
        // Sequence-reuse writes no second ledger row (unique device+
        // sequence); it is refused with a reason + typed conflict.
        world.Ingestions.Items.Should().HaveCount(3);
        world.Ingestions.Items.Should().OnlyContain(i =>
            i.Status == OfflineIngestion.Rejected);
    }

    [Fact]
    public async Task SequenceGapAndClockSkew_AcceptedWithConflicts()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        await world.IngestAsync(deviceId, credential, SaleDoc(session.Id, skuId));

        var gapped = SaleDoc(session.Id, skuId, sequence: 5,
            invoice: "INV-OFF-5",
            createdAt: DateTimeOffset.UtcNow.AddHours(2));
        var ack = await world.IngestAsync(deviceId, credential, gapped);
        ack.Outcome.Should().Be("ACCEPTED_WITH_CONFLICTS");
        ack.Conflicts.Select(c => c.ConflictType).Should().Contain(new[]
        {
            SyncConflict.SequenceGap, SyncConflict.ClockSkew,
        });
    }

    [Fact]
    public async Task NonSaleDocuments_ReturnCapAndCountSyncsOnce()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var overCap = new IngestDocumentRequest("RETURN", Guid.NewGuid(), 1,
            "idem-ret-1", null, StoreId, TillId, null, null,
            DateTimeOffset.UtcNow, 7, CashierId, 6000m,
            Array.Empty<IngestLineRequest>(),
            Array.Empty<IngestPaymentRequest>(), Reference: "INV-9");
        var rejected = await world.IngestAsync(deviceId, credential, overCap);
        rejected.Outcome.Should().Be("REJECTED");
        rejected.ReasonCode.Should().Be("RETURN_OVER_CAP");

        var count = new IngestDocumentRequest("COUNT", Guid.NewGuid(), 2,
            "idem-count-1", null, StoreId, TillId, null, null,
            DateTimeOffset.UtcNow, 7, CashierId, 0m,
            new[] { new IngestLineRequest(Guid.NewGuid(), 12m, 0m, 0m, 0m) },
            Array.Empty<IngestPaymentRequest>(), Reference: "COUNT-1");
        var accepted = await world.IngestAsync(deviceId, credential, count);
        accepted.Outcome.Should().Be("ACCEPTED");
        var replay = await world.IngestAsync(deviceId, credential, count);
        replay.Outcome.Should().Be("DUPLICATE");
        world.Outbox.Written.Count(w =>
            w.EventType == nameof(PosOfflineDocumentIngested)).Should().Be(1);
    }

    [Fact]
    public async Task FleetAndStatus_RealIngestionFigures()
    {
        var world = new World();
        var (deviceId, credential) = await world.EnrolledTillAsync();
        var session = world.SeedOpenSession();
        var skuId = Guid.NewGuid();
        await world.IngestAsync(deviceId, credential,
            SaleDoc(session.Id, skuId, stockSnapshot: 0m));
        var bad = SaleDoc(session.Id, skuId, sequence: 2,
            invoice: "INV-OFF-2") with
        {
            Payments = new[] { new IngestPaymentRequest("CASH", 1m) },
        };
        await world.IngestAsync(deviceId, credential, bad);

        var fleet = await new FleetHealthQueryHandler(world.Devices, world.Pack,
            world.Sessions, world.Assignments, ingestions: world.Ingestions)
            .Handle(new FleetHealthQuery(StoreId, Admin), CancellationToken.None);
        fleet.IsSuccess.Should().BeTrue();
        var row = fleet.Value!.Single();
        row.IngestionRejectedCount.Should().Be(1);
        row.OpenConflictCount.Should().BeGreaterThan(0);
        row.IngestionPendingValue.Should().Be(100m);
        row.IngestionOldestPendingAt.Should().NotBeNull();
        row.Device.LastIngestedSequence.Should().Be(2);

        var status = await new IngestionStatusQueryHandler(world.Devices,
            world.Ingestions).Handle(
                new IngestionStatusQuery(deviceId, credential),
                CancellationToken.None);
        status.IsSuccess.Should().BeTrue();
        status.Value!.AcceptedCount.Should().Be(1);
        status.Value.RejectedCount.Should().Be(1);
        status.Value.Rejected.Should().ContainSingle(r =>
            r.ReasonCode == "PAYMENT_UNDERCOVERED");
    }

    [Fact]
    public async Task HsnPropagation_PackCarriesGstRate()
    {
        var world = new World();
        var handler = new MasterPropagationHandler(world.Inbox, world.Pack,
            world.Uow);
        var hsnId = Guid.NewGuid();
        var evt = new CatalogHsnMasterCreated(world.TenantId, hsnId, "1006",
            "Rice", 5m, DateTimeOffset.UtcNow);
        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue();
        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue(); // replay
        world.Pack.Items.Should().ContainSingle(i =>
            i.EntityType == MasterPackItem.Hsn && i.Payload.Contains("1006"));
        world.Pack.Changes.Should().ContainSingle();
    }
}

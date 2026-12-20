using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Commands.Ingestion;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Consumers;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Slice 10 Part B (S-E13.5 + customer device-pack producer): till
/// customer linking before/after completion, walk-in, customer tenders
/// (CREDIT/POINTS/COUPON) fail-closed and free-text credit fenced,
/// privacy-scoped customer pack with tombstones, offline customer
/// tenders conflicted for reconciliation (never silent double-spend).
/// </summary>
public sealed class Slice10PartBTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid CashierId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();
    private static readonly Guid CustomerA = Guid.NewGuid();
    private static readonly Guid CustomerB = Guid.NewGuid();

    private static PosActor Cashier => PosActor.Unrestricted(CashierId, "pos.sell");
    private static PosActor Manager => PosActor.Unrestricted(ManagerId,
        "pos.sell", "pos.customer.attach");

    private sealed class World
    {
        public FakeUnitOfWork Uow { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeInboxStore Inbox { get; } = new();
        public FakeDaySessionRepository Sessions { get; } = new(new List<DaySession>());
        public FakeSaleRepository Sales { get; }
        public FakeSaleLineRepository Lines { get; } = new(new List<SaleLine>());
        public FakeSalePaymentRepository Payments { get; } = new(new List<SalePayment>());
        public FakePosAuditLogRepository Audit { get; } = new(new List<PosAuditLog>());
        public Slice4DeviceSyncTests.FakePack Pack { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();

        public World()
        {
            Sales = new FakeSaleRepository(new List<Sale>(), new List<SalePayment>());
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Audit.Flush);
            Uow.RegisterFlush(Inbox.Flush);
        }

        public Sale SeedSale(Guid? customerId = null, bool completed = false)
        {
            var session = DaySession.Create(StoreId, TillId, CashierId, 5000m).Value!;
            Sessions.Seed(session);
            var sale = Sale.Create("INV-T-1", StoreId, TillId, session.Id,
                customerId, false, $"idem-{Guid.NewGuid():N}").Value!;
            Sales.Seed(sale);
            var line = SaleLine.Create(sale.Id, Guid.NewGuid(), 1m, 1000m, 0m, 0m, null).Value!;
            Lines.Seed(line);
            sale.Recalculate(new[] { line });
            if (completed)
            {
                var payment = SalePayment.Create(sale.Id, SalePayment.Cash, 1000m,
                    null, SalePayment.Captured).Value!;
                Payments.Seed(payment);
                sale.Complete().IsSuccess.Should().BeTrue();
            }

            return sale;
        }

        public AttachCustomerCommandHandler AttachHandler() => new(
            Sales, Lines, Payments, Uow, Outbox,
            new FixedTenantProvider(TenantId), Audit);

        public AddSalePaymentCommandHandler PayHandler() => new(
            Sales, Payments, Uow);

        public MasterPropagationHandler Propagation() => new(Inbox, Pack, Uow);
    }

    [Fact]
    public async Task AttachDraft_Change_WalkIn_AuditedMaskedPhone()
    {
        var w = new World();
        var sale = w.SeedSale();
        var attached = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerA, "9876543210"), false,
            Cashier), CancellationToken.None);
        attached.IsSuccess.Should().BeTrue(attached.Error?.Message);
        attached.Value!.CustomerId.Should().Be(CustomerA);
        attached.Value.CustomerPhone.Should().Be("9876543210");
        attached.Value.CustomerAttachedAt.Should().NotBeNull();

        var changed = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerB, "9000000001"), false,
            Cashier), CancellationToken.None);
        changed.Value!.CustomerId.Should().Be(CustomerB);

        var walkIn = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(null), false, Cashier),
            CancellationToken.None);
        walkIn.Value!.CustomerId.Should().BeNull();
        walkIn.Value.CustomerPhone.Should().BeNull();

        w.Audit.Items.Select(a => a.Action).Should().Contain(new[]
        {
            PosAuditLog.CustomerAttached, PosAuditLog.CustomerDetached,
        });
        w.Audit.Items.Should().OnlyContain(a =>
            a.Details == null || !a.Details.Contains("9876543210"));
    }

    [Fact]
    public async Task BoundCustomerTender_BlocksChangeAndDetach()
    {
        var w = new World();
        var sale = w.SeedSale(CustomerA);
        var pay = await w.PayHandler().Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("CREDIT", 500m, CustomerA.ToString(),
                "AUTHORISED", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)))), CancellationToken.None);
        pay.IsSuccess.Should().BeTrue(pay.Error?.Message);

        var change = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerB, "9000000001"), false,
            Cashier), CancellationToken.None);
        change.IsFailure.Should().BeTrue();
        change.Error!.Message.Should().Contain("remove that tender");

        var detach = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(null), false, Cashier),
            CancellationToken.None);
        detach.IsFailure.Should().BeTrue();
        sale.CustomerId.Should().Be(CustomerA);
    }

    [Fact]
    public async Task CreditTender_WalkInAndFreeTextRefused_CustomerIdAccepted()
    {
        var w = new World();
        var walkIn = w.SeedSale();
        var noCustomer = await w.PayHandler().Handle(new AddSalePaymentCommand(
            walkIn.Id, new AddSalePaymentRequest("CREDIT", 100m, "Ramesh",
                "AUTHORISED", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)))),
            CancellationToken.None);
        noCustomer.IsFailure.Should().BeTrue();
        noCustomer.Error!.Message.Should().Contain("identified customer");

        var sale = w.SeedSale(CustomerA);
        var freeText = await w.PayHandler().Handle(new AddSalePaymentCommand(
            sale.Id, new AddSalePaymentRequest("CREDIT", 100m, "Ramesh udhaar",
                "AUTHORISED", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)))),
            CancellationToken.None);
        freeText.IsFailure.Should().BeTrue();
        freeText.Error!.Message.Should().Contain("free-text credit reference");

        var wrongCustomer = await w.PayHandler().Handle(new AddSalePaymentCommand(
            sale.Id, new AddSalePaymentRequest("CREDIT", 100m,
                CustomerB.ToString(), "AUTHORISED",
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)))), CancellationToken.None);
        wrongCustomer.IsFailure.Should().BeTrue();

        var ok = await w.PayHandler().Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("CREDIT", 100m, CustomerA.ToString(),
                "AUTHORISED", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)))),
            CancellationToken.None);
        ok.IsSuccess.Should().BeTrue(ok.Error?.Message);
        ok.Value!.Reference.Should().Be(CustomerA.ToString());
    }

    [Fact]
    public async Task PointsAndCouponTenders_RequireCustomerAndTypedReference()
    {
        var w = new World();
        var walkIn = w.SeedSale();
        (await w.PayHandler().Handle(new AddSalePaymentCommand(walkIn.Id,
            new AddSalePaymentRequest("POINTS", 25m,
                $"PTS:{walkIn.Id}:100", "AUTHORISED")), CancellationToken.None))
            .IsFailure.Should().BeTrue();
        (await w.PayHandler().Handle(new AddSalePaymentCommand(walkIn.Id,
            new AddSalePaymentRequest("COUPON", 50m, "WELCOME10",
                "AUTHORISED")), CancellationToken.None)).IsFailure.Should().BeTrue();

        var sale = w.SeedSale(CustomerA);
        (await w.PayHandler().Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("POINTS", 25m, "100 points",
                "AUTHORISED")), CancellationToken.None)).IsFailure.Should().BeTrue();
        var points = await w.PayHandler().Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("POINTS", 25m, $"PTS:{sale.Id}:100",
                "AUTHORISED")), CancellationToken.None);
        points.IsSuccess.Should().BeTrue(points.Error?.Message);

        var coupon = await w.PayHandler().Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("COUPON", 50m, " welcome10 ",
                "AUTHORISED")), CancellationToken.None);
        coupon.IsSuccess.Should().BeTrue(coupon.Error?.Message);
        coupon.Value!.Reference.Should().Be("WELCOME10");
    }

    [Fact]
    public async Task AttachAfterWalkIn_PermissionGated_EmitsEarnEvent_CannotMove()
    {
        var w = new World();
        var sale = w.SeedSale(completed: true);

        var cashierTry = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerA, "9876543210"), true,
            Cashier), CancellationToken.None);
        cashierTry.IsFailure.Should().BeTrue();
        cashierTry.Error!.Code.Should().Be("forbidden");

        // Pre-completion endpoint cannot attach after completion.
        var wrongEndpoint = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerA, "9876543210"), false,
            Manager), CancellationToken.None);
        wrongEndpoint.IsFailure.Should().BeTrue();

        var ok = await w.AttachHandler().Handle(new AttachCustomerCommand(
            sale.Id, new AttachCustomerRequest(CustomerA, "9876543210"), true,
            Manager), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue(ok.Error?.Message);
        w.Outbox.Written.Should().ContainSingle(e =>
            e.EventType == nameof(PosSaleCustomerAttached));
        w.Audit.Items.Should().Contain(a =>
            a.Action == PosAuditLog.CustomerAttachedAfterSale);

        // Completed sale never moves between customers or detaches.
        (await w.AttachHandler().Handle(new AttachCustomerCommand(sale.Id,
            new AttachCustomerRequest(CustomerB, "9000000001"), true, Manager),
            CancellationToken.None)).IsFailure.Should().BeTrue();
        (await w.AttachHandler().Handle(new AttachCustomerCommand(sale.Id,
            new AttachCustomerRequest(null), true, Manager),
            CancellationToken.None)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task CustomerPack_CreateBalanceMerge_StaleNoRegress()
    {
        var w = new World();
        var t0 = DateTimeOffset.UtcNow.AddHours(-2);
        await w.Propagation().HandleAsync(new CustomerCreated(
            w.TenantId, CustomerA, "C1", "Meera", t0, "9876543210", true));
        var item = w.Pack.Items.Single();
        item.EntityType.Should().Be(MasterPackItem.Customer);
        item.ScopeKey.Should().Be("ALL");
        item.Payload.Should().Contain("9876543210").And.Contain("Meera");

        await w.Propagation().HandleAsync(new LoyaltyPointsEarned(w.TenantId,
            CustomerA, Guid.NewGuid(), null, 320, 320, t0.AddHours(1)));
        await w.Propagation().HandleAsync(new CustomerCreditLimitChanged(
            w.TenantId, CustomerA, 5000m, t0.AddHours(1)));
        await w.Propagation().HandleAsync(new CustomerCreditDebited(w.TenantId,
            CustomerA, null, 1200m, 1200m, t0.AddHours(1).AddMinutes(1)));
        item = w.Pack.Items.Single();
        item.Payload.Should().Contain("\"pointsBalance\":320");
        item.Payload.Should().Contain("\"udhaarBalance\":1200");
        item.Payload.Should().Contain("\"udhaarLimit\":5000");

        // Stale balance event must not regress the snapshot.
        await w.Propagation().HandleAsync(new LoyaltyPointsEarned(w.TenantId,
            CustomerA, Guid.NewGuid(), null, 10, 10, t0.AddMinutes(30)));
        w.Pack.Items.Single().Payload.Should().Contain("\"pointsBalance\":320");

        // Consent flip propagates.
        await w.Propagation().HandleAsync(new CustomerConsentChanged(w.TenantId,
            CustomerA, false, "SMS_STOP", t0.AddHours(1).AddMinutes(5)));
        w.Pack.Items.Single().Payload.Should().Contain("\"marketingConsent\":false");
    }

    [Fact]
    public async Task CustomerPack_MergeTombstoneSurvivorPointer_EraseDelete()
    {
        var w = new World();
        var now = DateTimeOffset.UtcNow;
        await w.Propagation().HandleAsync(new CustomerCreated(
            w.TenantId, CustomerA, "C1", "Meera", now, "9876543210", true));
        await w.Propagation().HandleAsync(new CustomerCreated(
            w.TenantId, CustomerB, "C2", "Meera J", now, "9000000001", false));

        await w.Propagation().HandleAsync(new CustomerMerged(
            w.TenantId, CustomerB, CustomerA, 100, now.AddMinutes(1)));
        var loser = w.Pack.Items.Single(i => i.EntityId == CustomerB);
        loser.IsSellable.Should().BeFalse();
        loser.Payload.Should().Contain(CustomerA.ToString());
        loser.Payload.Should().NotContain("9000000001");
        w.Pack.Changes.Should().Contain(c => c.EntityId == CustomerB
            && c.Operation == MasterChange.Block);

        await w.Propagation().HandleAsync(new CustomerErased(
            w.TenantId, CustomerA, now.AddMinutes(2)));
        var erased = w.Pack.Items.Single(i => i.EntityId == CustomerA);
        erased.Payload.Should().Contain("\"erased\":true");
        erased.Payload.Should().NotContain("9876543210");
        w.Pack.Changes.Should().Contain(c => c.EntityId == CustomerA
            && c.Operation == MasterChange.Delete);
    }

    [Fact]
    public async Task CustomerPack_TillSnapshotBootstrap_FullFields()
    {
        var w = new World();
        var now = DateTimeOffset.UtcNow;
        await w.Propagation().HandleAsync(
            new CustomerTillSnapshotChanged(w.TenantId, CustomerA, "9876543210",
                "Meera", "SILVER", 450, 8000m, 1500m, true, "ACTIVE", now));
        var item = w.Pack.Items.Single();
        item.Payload.Should().Contain("\"tier\":\"SILVER\"");
        item.Payload.Should().Contain("\"pointsBalance\":450");
        item.Payload.Should().Contain("\"snapshotAt\"");
    }
}

using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Queries.Audit;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Slice 3 POS integrity (S-E2.1, S-E2.2, S-E2.11, S-E2.12, S-E5.1, S-E5.2):
/// actor/approver from JWT identities, store scope, business date, close
/// guards with manager override, aggregate payment sum, audit log.
/// </summary>
public sealed class Slice3IntegrityTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid OtherStoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid CashierId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();

    private static PosActor Cashier(params Guid[] stores) => new(CashierId,
        new HashSet<string> { "pos.sell", "pos.day.open", "pos.day.close", "pos.void" },
        stores.ToHashSet());

    private static PosActor Manager(params string[] perms) =>
        PosActor.Unrestricted(ManagerId, perms);

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public FakeDaySessionRepository Sessions { get; }
        public FakeSaleRepository Sales { get; }
        public FakeSaleLineRepository Lines { get; }
        public FakeSalePaymentRepository Payments { get; }
        public FakeVoidRepository Voids { get; }
        public FakeOfflineSyncQueueRepository Queue { get; }
        public FakeSyncConflictRepository Conflicts { get; }
        public FakePosAuditLogRepository Audit { get; }
        public ITenantProvider Tenant { get; } = new FixedTenantProvider(Guid.NewGuid());

        public World()
        {
            Sessions = new FakeDaySessionRepository(Db.Sessions);
            Sales = new FakeSaleRepository(Db.Sales, Db.Payments);
            Lines = new FakeSaleLineRepository(Db.Lines);
            Payments = new FakeSalePaymentRepository(Db.Payments);
            Voids = new FakeVoidRepository(Db.Voids);
            Queue = new FakeOfflineSyncQueueRepository(Db.Queue, Db.Sales);
            Conflicts = new FakeSyncConflictRepository(Db.Conflicts, Db.Sales);
            Audit = new FakePosAuditLogRepository(Db.AuditLogs);
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Voids.Flush);
            Uow.RegisterFlush(Queue.Flush);
            Uow.RegisterFlush(Conflicts.Flush);
            Uow.RegisterFlush(Audit.Flush);
        }

        public DaySession SeedSession()
        {
            var session = DaySession.Create(StoreId, TillId, CashierId, 5000m,
                new DateOnly(2026, 12, 19)).Value!;
            Sessions.Seed(session);
            return session;
        }

        public Sale SeedCompletedSale(Guid sessionId, decimal total = 100m)
        {
            var sale = Sale.Create("INV-" + Guid.NewGuid().ToString("N")[..8], StoreId, TillId,
                sessionId, null, false, "key-" + Guid.NewGuid().ToString("N")[..8]).Value!;
            Sales.Seed(sale);
            var line = SaleLine.Create(sale.Id, Guid.NewGuid(), 1m, total, 0m, 0m, null).Value!;
            Lines.Seed(line);
            sale.Recalculate(new[] { line });
            sale.Complete();
            return sale;
        }
    }

    [Fact]
    public async Task OpenDay_UnassignedStore_Forbidden_AssignedStore_ActorStamped()
    {
        var world = new World();
        var handler = new OpenDaySessionCommandHandler(world.Sessions, world.Uow,
            world.Outbox, world.Tenant, world.Audit);

        var denied = await handler.Handle(new OpenDaySessionCommand(
            new OpenDaySessionRequest(OtherStoreId, TillId, 5000m), Cashier(StoreId)),
            CancellationToken.None);
        denied.IsFailure.Should().BeTrue();
        denied.Error!.Code.Should().Be("forbidden");

        var opened = await handler.Handle(new OpenDaySessionCommand(
            new OpenDaySessionRequest(StoreId, TillId, 5000m), Cashier(StoreId)),
            CancellationToken.None);
        opened.IsSuccess.Should().BeTrue();
        opened.Value!.OpenedBy.Should().Be(CashierId);
        opened.Value.BusinessDate.Should().NotBe(default);
        world.Audit.Items.Should().ContainSingle(a =>
            a.Action == PosAuditLog.DayOpened && a.ActorId == CashierId);
    }

    [Fact]
    public async Task OpenDay_NoActor_Unauthorized()
    {
        var world = new World();
        var handler = new OpenDaySessionCommandHandler(world.Sessions, world.Uow,
            world.Outbox, world.Tenant, world.Audit);
        var result = await handler.Handle(new OpenDaySessionCommand(
            new OpenDaySessionRequest(StoreId, TillId, 5000m)), CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("unauthorized");
    }

    [Fact]
    public void BusinessDate_CutoffAndTimezone()
    {
        var options = new BusinessDayOptions("Asia/Kolkata", "04:00");
        // 2026-12-19 20:00 UTC = 2026-12-20 01:30 IST, before 04:00 cut-off.
        options.BusinessDate(new DateTimeOffset(2026, 12, 19, 20, 0, 0, TimeSpan.Zero))
            .Should().Be(new DateOnly(2026, 12, 19));
        // 2026-12-19 23:00 UTC = 2026-12-20 04:30 IST, after cut-off.
        options.BusinessDate(new DateTimeOffset(2026, 12, 19, 23, 0, 0, TimeSpan.Zero))
            .Should().Be(new DateOnly(2026, 12, 20));
    }

    [Fact]
    public async Task CreateSale_OtherStoreThanSession_Rejected()
    {
        var world = new World();
        var session = world.SeedSession();
        var handler = new CreateSaleCommandHandler(world.Sales, world.Sessions, world.Uow);
        var result = await handler.Handle(new CreateSaleCommand(
            new CreateSaleRequest("INV-X", OtherStoreId, TillId, session.Id, null, false, "k1"),
            PosActor.Unrestricted(CashierId, "pos.sell")), CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task Void_WithoutApprover_Unauthorized_ApproverWithoutPermission_Forbidden()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedCompletedSale(session.Id);
        var handler = new VoidSaleCommandHandler(world.Sales, world.Lines, world.Voids,
            world.Uow, world.Outbox, world.Tenant, world.Audit);

        var noApprover = await handler.Handle(new VoidSaleCommand(sale.Id,
            new VoidSaleRequest("CUSTOMER_LEFT"), Cashier(StoreId)), CancellationToken.None);
        noApprover.Error!.Code.Should().Be("unauthorized");

        var weakApprover = await handler.Handle(new VoidSaleCommand(sale.Id,
            new VoidSaleRequest("CUSTOMER_LEFT"), Cashier(StoreId),
            Manager("pos.sell")), CancellationToken.None);
        weakApprover.Error!.Code.Should().Be("forbidden");

        var ok = await handler.Handle(new VoidSaleCommand(sale.Id,
            new VoidSaleRequest("CUSTOMER_LEFT"), Cashier(StoreId),
            Manager("pos.void.approve")), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        world.Audit.Items.Should().ContainSingle(a =>
            a.Action == PosAuditLog.SaleVoided && a.ActorId == CashierId
            && a.ApproverId == ManagerId);
    }

    [Fact]
    public async Task Close_WithDraft_Blocked_OverrideWithManager_SucceedsAndAudits()
    {
        var world = new World();
        var session = world.SeedSession();
        var draft = Sale.Create("INV-D", StoreId, TillId, session.Id, null, false, "kd").Value!;
        world.Sales.Seed(draft);
        var handler = new CloseDaySessionCommandHandler(world.Sessions, world.Sales,
            world.Payments, world.Uow, world.Outbox, world.Tenant, world.Queue,
            world.Conflicts, world.Audit);

        var blocked = await handler.Handle(new CloseDaySessionCommand(session.Id,
            new CloseDaySessionRequest(5000m), Cashier(StoreId)), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("conflict");

        var closed = await handler.Handle(new CloseDaySessionCommand(session.Id,
            new CloseDaySessionRequest(5000m, "Draft abandoned, till must close"),
            Cashier(StoreId), Manager("pos.day.close.override")), CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();
        closed.Value!.ClosedBy.Should().Be(CashierId);
        closed.Value.CloseApprovedBy.Should().Be(ManagerId);
        world.Audit.Items.Should().ContainSingle(a =>
            a.Action == PosAuditLog.DayCloseOverride && a.ApproverId == ManagerId);
    }

    [Fact]
    public async Task Complete_AfterClose_Rejected_AndOver100Payments_AggregateCovers()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = Sale.Create("INV-P", StoreId, TillId, session.Id, null, false, "kp").Value!;
        world.Sales.Seed(sale);
        var line = SaleLine.Create(sale.Id, Guid.NewGuid(), 1m, 101m, 0m, 0m, null).Value!;
        world.Lines.Seed(line);
        sale.Recalculate(new[] { line });
        for (var i = 0; i < 101; i++)
        {
            world.Payments.Seed(SalePayment.Create(sale.Id, "CASH", 1m, null, "CAPTURED").Value!);
        }

        var handler = new CompleteSaleCommandHandler(world.Sales, world.Lines, world.Payments,
            world.Uow, world.Outbox, world.Tenant, world.Sessions);
        var completed = await handler.Handle(
            new CompleteSaleCommand(sale.Id, Cashier(StoreId)), CancellationToken.None);
        completed.IsSuccess.Should().BeTrue();

        // Second draft completes after the session closes: rejected.
        var draft2 = Sale.Create("INV-Q", StoreId, TillId, session.Id, null, false, "kq").Value!;
        world.Sales.Seed(draft2);
        var line2 = SaleLine.Create(draft2.Id, Guid.NewGuid(), 1m, 10m, 0m, 0m, null).Value!;
        world.Lines.Seed(line2);
        draft2.Recalculate(new[] { line2 });
        world.Payments.Seed(SalePayment.Create(draft2.Id, "CASH", 10m, null, "CAPTURED").Value!);
        session.Close(5101m, 5101m, CashierId);

        var late = await handler.Handle(
            new CompleteSaleCommand(draft2.Id, Cashier(StoreId)), CancellationToken.None);
        late.IsFailure.Should().BeTrue();
        late.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void LegacyPosWrite_ImpliesSellNotVoidCloseResolve()
    {
        var actor = new PosActor(CashierId,
            new HashSet<string> { "pos.read", "pos.write" }, new HashSet<Guid> { StoreId });
        actor.Has("pos.sell").Should().BeTrue();
        actor.Has("pos.day.open").Should().BeTrue();
        actor.Has("pos.void").Should().BeFalse();
        actor.Has("pos.day.close").Should().BeFalse();
        actor.Has("pos.sync.resolve").Should().BeFalse();
    }

    [Fact]
    public async Task AuditQuery_StoreScopedActor_SeesOnlyOwnStore()
    {
        var world = new World();
        world.Audit.Seed(PosAuditLog.Create(StoreId, TillId, CashierId, null,
            PosAuditLog.DayOpened, "DaySession", Guid.NewGuid(), null, null).Value!);
        world.Audit.Seed(PosAuditLog.Create(OtherStoreId, TillId, CashierId, null,
            PosAuditLog.DayOpened, "DaySession", Guid.NewGuid(), null, null).Value!);
        var handler = new ListPosAuditLogQueryHandler(world.Audit);

        var page = await handler.Handle(new ListPosAuditLogQuery(
            new PaginationParams(1, 20), null, null, null, Cashier(StoreId)),
            CancellationToken.None);
        page.IsSuccess.Should().BeTrue();
        page.Value!.Items.Should().ContainSingle(i => i.StoreId == StoreId);

        var denied = await handler.Handle(new ListPosAuditLogQuery(
            new PaginationParams(1, 20), OtherStoreId, null, null, Cashier(StoreId)),
            CancellationToken.None);
        denied.Error!.Code.Should().Be("forbidden");
    }
}

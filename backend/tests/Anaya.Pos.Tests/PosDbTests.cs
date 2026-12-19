using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Commands.SyncConflicts;
using Anaya.Shared.Contracts;
using Anaya.Pos.Domain;
using Anaya.Pos.Infrastructure;
using Anaya.Pos.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Database-gated tests (skipped unless POS_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (invoice number, idempotency key) and foreign keys are enforced by the
/// database, the tenant query filter hides other tenants' rows, and the
/// real <c>EfInboxStore</c> records an event id exactly once — the second
/// recording returns false.
///
/// The schema is sql/08_pos.sql (10 tables incl. pos_audit_log, schema "pos"), run by Babi —
/// never by EF migrations. These tests assume it is already applied to the
/// database POS_TEST_CONNECTION points at.
/// </summary>
public sealed class PosDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    private static PosActor Actor(Guid userId) => PosActor.Unrestricted(userId,
        "pos.sell", "pos.day.open", "pos.day.close", "pos.void");
    private static PosActor Approver(Guid userId) =>
        PosActor.Unrestricted(userId, "pos.void.approve");

    public PosDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task DaySession_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        Guid sessionId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new OpenDaySessionCommandHandler(
                new DaySessionRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new OpenDaySessionCommand(new OpenDaySessionRequest(
                    Guid.NewGuid(), Guid.NewGuid(), 5000m), Actor(Guid.NewGuid())),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            sessionId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var session = await db.DaySessions.FirstOrDefaultAsync(s => s.Id == sessionId);
            session.Should().NotBeNull();
            session!.TenantId.Should().Be(_fixture.TenantId);
            session.Status.Should().Be(DaySession.Open);
            session.OpeningCash.Should().Be(5000m);
            session.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == sessionId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(PosDaySessionOpened));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_OpenSaleCompleteClose_ThroughRealRepositories()
    {
        var storeId = Guid.NewGuid();
        var tillId = Guid.NewGuid();
        var openedBy = Guid.NewGuid();
        var invoiceSuffix = Guid.NewGuid().ToString("N")[..8];

        Guid sessionId;
        Guid sale1Id;
        Guid sale2Id;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var sessions = new DaySessionRepository(db);
            var sales = new SaleRepository(db);
            var lines = new SaleLineRepository(db);
            var payments = new SalePaymentRepository(db);

            var session = await new OpenDaySessionCommandHandler(sessions, db, outbox, tenant)
                .Handle(new OpenDaySessionCommand(new OpenDaySessionRequest(
                    storeId, tillId, 5000m), Actor(openedBy)), CancellationToken.None);
            session.IsSuccess.Should().BeTrue();
            sessionId = session.Value!.Id;

            // Sale 1: 330 total, cash 400 authorised — capped at 330 at close.
            var sale1 = await new CreateSaleCommandHandler(sales, sessions, db)
                .Handle(new CreateSaleCommand(new CreateSaleRequest(
                    "INV-" + invoiceSuffix + "-1", storeId, tillId, sessionId, null, false,
                    "key-" + invoiceSuffix + "-1"), Actor(openedBy)), CancellationToken.None);
            sale1.IsSuccess.Should().BeTrue();
            sale1Id = sale1.Value!.Id;

            var line1 = await new AddSaleLineCommandHandler(sales, lines, db)
                .Handle(new AddSaleLineCommand(sale1Id,
                    new AddSaleLineRequest(Guid.NewGuid(), 1m, 330m, 0m, 0m, null)),
                    CancellationToken.None);
            line1.IsSuccess.Should().BeTrue();

            var payment1 = await new AddSalePaymentCommandHandler(sales, payments, db)
                .Handle(new AddSalePaymentCommand(sale1Id,
                    new AddSalePaymentRequest("CASH", 400m, null, null)), CancellationToken.None);
            payment1.IsSuccess.Should().BeTrue();

            var completed1 = await new CompleteSaleCommandHandler(sales, lines, payments, db, outbox, tenant)
                .Handle(new CompleteSaleCommand(sale1Id, Actor(openedBy)), CancellationToken.None);
            completed1.IsSuccess.Should().BeTrue();
            completed1.Value!.GrandTotal.Should().Be(330m);

            // Sale 2: 100 total, UPI 100 — not cash, not counted at close.
            var sale2 = await new CreateSaleCommandHandler(sales, sessions, db)
                .Handle(new CreateSaleCommand(new CreateSaleRequest(
                    "INV-" + invoiceSuffix + "-2", storeId, tillId, sessionId, null, false,
                    "key-" + invoiceSuffix + "-2"), Actor(openedBy)), CancellationToken.None);
            sale2.IsSuccess.Should().BeTrue();
            sale2Id = sale2.Value!.Id;

            await new AddSaleLineCommandHandler(sales, lines, db)
                .Handle(new AddSaleLineCommand(sale2Id,
                    new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, 0m, null)),
                    CancellationToken.None);
            await new AddSalePaymentCommandHandler(sales, payments, db)
                .Handle(new AddSalePaymentCommand(sale2Id,
                    new AddSalePaymentRequest("UPI", 100m, null, null)), CancellationToken.None);
            var completed2 = await new CompleteSaleCommandHandler(sales, lines, payments, db, outbox, tenant)
                .Handle(new CompleteSaleCommand(sale2Id, Actor(openedBy)), CancellationToken.None);
            completed2.IsSuccess.Should().BeTrue();

            // Close: expected 5000 + 330 (capped) = 5330.
            var closed = await new CloseDaySessionCommandHandler(sessions, sales, payments, db, outbox, tenant)
                .Handle(new CloseDaySessionCommand(sessionId, new CloseDaySessionRequest(5330m),
                    Actor(openedBy)),
                    CancellationToken.None);
            closed.IsSuccess.Should().BeTrue();
            closed.Value!.ExpectedCash.Should().Be(5330m);
            closed.Value.Variance.Should().Be(0m);
        }

        // Re-read: the session is CLOSED, the sales are COMPLETED, the
        // outbox holds one event per meaningful transition.
        using (var db = _fixture.CreateDbContext())
        {
            var session = await db.DaySessions.FirstOrDefaultAsync(s => s.Id == sessionId);
            session!.Status.Should().Be(DaySession.Closed);

            var sale1 = await db.Sales.FirstOrDefaultAsync(s => s.Id == sale1Id);
            sale1!.Status.Should().Be(Sale.Completed);
            sale1.GrandTotal.Should().Be(330m);

            var events = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .OrderBy(e => e.OccurredAt)
                .Select(e => e.EventType)
                .ToListAsync();
            events.Should().Contain(nameof(PosDaySessionOpened));
            events.Should().Contain(nameof(PosSaleCompleted));
            events.Should().Contain(nameof(PosDaySessionClosed));
            events.Should().HaveCount(4);
        }
    }

    [RequiresPostgres]
    public async Task SaleVoid_ThroughRealRepositories_VoidRecordAndStatus()
    {
        var storeId = Guid.NewGuid();
        var tillId = Guid.NewGuid();
        var invoice = "INV-" + Guid.NewGuid().ToString("N")[..8];
        var voidedBy = Guid.NewGuid();
        var approvedBy = Guid.NewGuid();

        Guid saleId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var sessions = new DaySessionRepository(db);
            var sales = new SaleRepository(db);
            var lines = new SaleLineRepository(db);
            var payments = new SalePaymentRepository(db);
            var voids = new VoidRepository(db);

            var session = await new OpenDaySessionCommandHandler(sessions, db, outbox, tenant)
                .Handle(new OpenDaySessionCommand(new OpenDaySessionRequest(
                    storeId, tillId, 5000m), Actor(voidedBy)), CancellationToken.None);
            session.IsSuccess.Should().BeTrue();

            var sale = await new CreateSaleCommandHandler(sales, sessions, db)
                .Handle(new CreateSaleCommand(new CreateSaleRequest(
                    invoice, storeId, tillId, session.Value!.Id, null, false,
                    "key-" + invoice), Actor(voidedBy)), CancellationToken.None);
            sale.IsSuccess.Should().BeTrue();
            saleId = sale.Value!.Id;

            await new AddSaleLineCommandHandler(sales, lines, db)
                .Handle(new AddSaleLineCommand(saleId,
                    new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, 0m, null)),
                    CancellationToken.None);
            await new AddSalePaymentCommandHandler(sales, payments, db)
                .Handle(new AddSalePaymentCommand(saleId,
                    new AddSalePaymentRequest("CASH", 100m, null, null)), CancellationToken.None);
            var completed = await new CompleteSaleCommandHandler(sales, lines, payments, db, outbox, tenant)
                .Handle(new CompleteSaleCommand(saleId, Actor(voidedBy)), CancellationToken.None);
            completed.IsSuccess.Should().BeTrue();

            var voided = await new VoidSaleCommandHandler(sales, lines, voids, db, outbox, tenant)
                .Handle(new VoidSaleCommand(saleId,
                    new VoidSaleRequest("CUSTOMER_LEFT"), Actor(voidedBy), Approver(approvedBy)),
                    CancellationToken.None);
            voided.IsSuccess.Should().BeTrue();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var sale = await db.Sales.FirstOrDefaultAsync(s => s.Id == saleId);
            sale!.Status.Should().Be(Sale.Voided);

            var voidRow = await db.Voids.FirstOrDefaultAsync(v => v.SaleId == saleId);
            voidRow.Should().NotBeNull();
            voidRow!.VoidedBy.Should().Be(voidedBy);
            voidRow.ApprovedBy.Should().Be(approvedBy);
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_InvoiceNumberAndIdempotencyKey_Enforced()
    {
        var invoice = "INV-" + Guid.NewGuid().ToString("N")[..8];
        var key = "key-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            var session = DaySession.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5000m).Value!;
            db.DaySessions.Add(session);
            await db.SaveChangesAsync();

            var sale1 = Sale.Create(invoice, Guid.NewGuid(), Guid.NewGuid(), session.Id, null, false, key).Value!;
            db.Sales.Add(sale1);
            await db.SaveChangesAsync();

            var duplicateInvoice = Sale.Create(invoice, Guid.NewGuid(), Guid.NewGuid(), session.Id, null, false,
                "key-" + Guid.NewGuid().ToString("N")[..8]).Value!;
            db.Sales.Add(duplicateInvoice);
            var duplicateInvoiceThrows = async () => await db.SaveChangesAsync();
            await duplicateInvoiceThrows.Should().ThrowAsync<DbUpdateException>();
            db.ChangeTracker.Clear();

            var duplicateKey = Sale.Create("INV-" + Guid.NewGuid().ToString("N")[..8],
                Guid.NewGuid(), Guid.NewGuid(), session.Id, null, false, key).Value!;
            db.Sales.Add(duplicateKey);
            var duplicateKeyThrows = async () => await db.SaveChangesAsync();
            await duplicateKeyThrows.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKey_SaleLineWithUnknownSale_Rejected()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, 0m, 0m, null).Value!;
            db.SaleLines.Add(line);

            var throws = async () => await db.SaveChangesAsync();
            await throws.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var otherTenantId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var session = DaySession.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5000m).Value!;
            db.DaySessions.Add(session);
            await db.SaveChangesAsync();
        }

        // Another tenant's context must not see this tenant's session.
        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var sessions = await otherDb.DaySessions.ToListAsync();
            sessions.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);
            var eventId = "PosSaleCompleted:" + Guid.NewGuid().ToString("N");

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();

            await db.SaveChangesAsync();

            var rows = await db.InboxEvents
                .IgnoreQueryFilters()
                .Where(e => e.EventId == eventId)
                .ToListAsync();
            rows.Should().ContainSingle();
            rows[0].Status.Should().Be("PROCESSED");
            rows[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task OfflineSyncQueue_RoundTrips_WithPayload()
    {
        var documentId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var queue = new OfflineSyncQueueRepository(db);
            var conflicts = new SyncConflictRepository(db);

            var enqueued = await new Anaya.Pos.Application.Commands.OfflineSync.EnqueueOfflineDocumentCommandHandler(queue, db)
                .Handle(new Anaya.Pos.Application.Commands.OfflineSync.EnqueueOfflineDocumentCommand(
                    new EnqueueOfflineDocumentRequest("SALE", documentId, "{\"total\":330}")),
                    CancellationToken.None);
            enqueued.IsSuccess.Should().BeTrue();

            var conflicted = await new Anaya.Pos.Application.Commands.OfflineSync.MarkOfflineSyncConflictCommandHandler(
                    queue, conflicts, db, outbox, tenant)
                .Handle(new Anaya.Pos.Application.Commands.OfflineSync.MarkOfflineSyncConflictCommand(
                    enqueued.Value!.Id, new MarkOfflineSyncConflictRequest("{\"total\":330}", "{\"total\":300}")),
                    CancellationToken.None);
            conflicted.IsSuccess.Should().BeTrue();
            conflicted.Value!.Status.Should().Be(OfflineSyncQueue.Conflict);
        }

        using (var db = _fixture.CreateDbContext())
        {
            var entry = await db.OfflineSyncQueue.FirstOrDefaultAsync(q => q.DocumentId == documentId);
            entry.Should().NotBeNull();
            entry!.Status.Should().Be(OfflineSyncQueue.Conflict);
            entry.Payload.Should().Be("{\"total\":330}");

            var conflict = await db.SyncConflicts.FirstOrDefaultAsync(c => c.DocumentId == documentId);
            conflict.Should().NotBeNull();
            conflict!.Status.Should().Be(SyncConflict.Open);
        }
    }
}

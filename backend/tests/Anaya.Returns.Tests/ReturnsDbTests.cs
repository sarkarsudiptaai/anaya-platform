using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Exchanges;
using Anaya.Returns.Application.Commands.Inspections;
using Anaya.Returns.Application.Commands.Refunds;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Domain;
using Anaya.Returns.Infrastructure;
using Anaya.Returns.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Returns.Tests;

/// <summary>
/// Database-gated tests (skipped unless RETURNS_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (return number, idempotency key) and foreign keys are enforced by the
/// database, the tenant query filter hides other tenants' rows, and the real
/// <c>EfInboxStore</c> records an event id exactly once — the second recording
/// returns false.
///
/// The schema is sql/10_returns.sql (7 tables, schema "returns"), run by
/// Babi — never by EF migrations. These tests assume it is already applied
/// to the database RETURNS_TEST_CONNECTION points at.
/// </summary>
public sealed class ReturnsDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public ReturnsDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [RequiresPostgres]
    public async Task Return_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var number = "RET-" + Guid.NewGuid().ToString("N")[..8];
        Guid returnId;
        Guid lineId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateReturnCommandHandler(
                new ReturnRepository(db), new ReturnLineRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateReturnCommand(new CreateReturnRequest(
                    number, Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
                    "DAMAGED", Today, "key-" + number,
                    new[] { new AddReturnLineRequest(Guid.NewGuid(), 2m, ReturnLine.Good, 660m) })),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            returnId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var ret = await db.Returns.FirstOrDefaultAsync(r => r.Id == returnId);
            ret.Should().NotBeNull();
            ret!.TenantId.Should().Be(_fixture.TenantId);
            ret.ReturnNumber.Should().Be(number);
            ret.Status.Should().Be(Return.Received);
            ret.Version.Should().Be(1);

            var line = await db.ReturnLines.FirstOrDefaultAsync(l => l.ReturnId == returnId);
            line.Should().NotBeNull();
            line!.QtyReturned.Should().Be(2m);
            line.QtyRestocked.Should().Be(0m);
            line.QtyDisposed.Should().Be(0m);
            line.ReturnedValue.Should().Be(660m); // stored snapshot round-trips
            lineId = line.Id;

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == returnId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.ReturnReceived));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task Return_FullFlow_RoundTrips_CreateInspectRestockClose()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        Guid returnId;
        Guid lineId;
        Guid inspectionId;
        var skuId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var returns = new ReturnRepository(db);
            var lines = new ReturnLineRepository(db);
            var inspections = new InspectionRepository(db);
            var refunds = new RefundRepository(db);

            var created = await new CreateReturnCommandHandler(returns, lines, db, outbox, tenant)
                .Handle(new CreateReturnCommand(new CreateReturnRequest(
                    "RET-" + suffix, Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(),
                    null, "DAMAGED", Today, "key-" + suffix,
                    new[] { new AddReturnLineRequest(skuId, 2m, ReturnLine.Good, 660m) })),
                    CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
            returnId = created.Value!.Id;
            created.Value.Status.Should().Be(Return.Received);

            var started = await new StartInspectionCommandHandler(returns, lines, db)
                .Handle(new StartInspectionCommand(returnId), CancellationToken.None);
            started.IsSuccess.Should().BeTrue();
            started.Value!.Status.Should().Be(Return.UnderInspection);

            var line = await db.ReturnLines.FirstOrDefaultAsync(l => l.ReturnId == returnId);
            line.Should().NotBeNull();
            lineId = line!.Id;

            var inspected = await new CreateInspectionCommandHandler(returns, inspections, db, outbox, tenant)
                .Handle(new CreateInspectionCommand(returnId,
                    new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, "Saleable")),
                    CancellationToken.None);
            inspected.IsSuccess.Should().BeTrue();
            inspectionId = inspected.Value!.Id;

            var updated = await new UpdateReturnLineCommandHandler(returns, lines, db)
                .Handle(new UpdateReturnLineCommand(returnId, lineId,
                    new UpdateReturnLineRequest(ReturnLine.Damaged, 1m, 1m)),
                    CancellationToken.None);
            updated.IsSuccess.Should().BeTrue();
            updated.Value!.QtyRestocked.Should().Be(1m);
            updated.Value.QtyDisposed.Should().Be(1m);

            var restocked = await new MarkRestockedCommandHandler(returns, lines, inspections, refunds, db, outbox, tenant)
                .Handle(new MarkRestockedCommand(returnId), CancellationToken.None);
            restocked.IsSuccess.Should().BeTrue();
            restocked.Value!.Status.Should().Be(Return.Restocked);

            var closed = await new CloseReturnCommandHandler(returns, db)
                .Handle(new CloseReturnCommand(returnId), CancellationToken.None);
            closed.IsSuccess.Should().BeTrue();
            closed.Value!.Status.Should().Be(Return.Closed);
        }

        // A fresh context re-reads the final states from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var ret = await db.Returns.FirstOrDefaultAsync(r => r.Id == returnId);
            ret.Should().NotBeNull();
            ret!.Status.Should().Be(Return.Closed);
            ret.TenantId.Should().Be(_fixture.TenantId);

            var line = await db.ReturnLines.FirstOrDefaultAsync(l => l.Id == lineId);
            line.Should().NotBeNull();
            line!.QtyReturned.Should().Be(2m);
            line.QtyRestocked.Should().Be(1m);
            line.QtyDisposed.Should().Be(1m);
            line.Condition.Should().Be(ReturnLine.Damaged);

            var inspection = await db.Inspections.FirstOrDefaultAsync(i => i.Id == inspectionId);
            inspection.Should().NotBeNull();
            inspection!.Result.Should().Be(Inspection.Restock);

            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnReceived");
            outboxRows.Should().Contain(e => e.EventType == "ReturnInspected");
            outboxRows.Should().Contain(e => e.EventType == "ReturnRestocked");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
    }

    [RequiresPostgres]
    public async Task Refund_FullFlow_RoundTrips_CreateApproveProcess_MarksReturnRefunded()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        Guid returnId;
        Guid refundId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var returns = new ReturnRepository(db);
            var lines = new ReturnLineRepository(db);
            var inspections = new InspectionRepository(db);
            var refunds = new RefundRepository(db);

            var created = await new CreateReturnCommandHandler(returns, lines, db, outbox, tenant)
                .Handle(new CreateReturnCommand(new CreateReturnRequest(
                    "RET-" + suffix, Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(),
                    null, "DAMAGED", Today, "key-" + suffix,
                    new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, 330m) })),
                    CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
            returnId = created.Value!.Id;

            await new StartInspectionCommandHandler(returns, lines, db)
                .Handle(new StartInspectionCommand(returnId), CancellationToken.None);

            var inspected = await new CreateInspectionCommandHandler(returns, inspections, db, outbox, tenant)
                .Handle(new CreateInspectionCommand(returnId,
                    new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
                    CancellationToken.None);
            inspected.IsSuccess.Should().BeTrue();

            // Account the line fully: refund-process now guards it (§7 (i)).
            var line = await db.ReturnLines.FirstOrDefaultAsync(l => l.ReturnId == returnId);
            var accounted = await new UpdateReturnLineCommandHandler(returns, lines, db)
                .Handle(new UpdateReturnLineCommand(returnId, line!.Id,
                    new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
                    CancellationToken.None);
            accounted.IsSuccess.Should().BeTrue();

            var refund = await new CreateRefundCommandHandler(returns, lines, inspections, refunds, db)
                .Handle(new CreateRefundCommand(returnId,
                    new CreateRefundRequest(100m, Refund.Upi)),
                    CancellationToken.None);
            refund.IsSuccess.Should().BeTrue();
            refund.Value!.Status.Should().Be(Refund.Pending);
            refundId = refund.Value.Id;

            var approved = await new ApproveRefundCommandHandler(returns, refunds, db)
                .Handle(new ApproveRefundCommand(returnId, refundId), CancellationToken.None);
            approved.IsSuccess.Should().BeTrue();
            approved.Value!.Status.Should().Be(Refund.Approved);

            var processed = await new ProcessRefundCommandHandler(returns, lines, refunds, db, outbox, tenant)
                .Handle(new ProcessRefundCommand(returnId, refundId), CancellationToken.None);
            processed.IsSuccess.Should().BeTrue();
            processed.Value!.Status.Should().Be(Refund.Processed);
            processed.Value.ProcessedAt.Should().NotBeNull();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var ret = await db.Returns.FirstOrDefaultAsync(r => r.Id == returnId);
            ret.Should().NotBeNull();
            ret!.Status.Should().Be(Return.Refunded);

            var refund = await db.Refunds.FirstOrDefaultAsync(r => r.Id == refundId);
            refund.Should().NotBeNull();
            refund!.Status.Should().Be(Refund.Processed);
            refund.Amount.Should().Be(100m);
            refund.Method.Should().Be(Refund.Upi);
            refund.ProcessedAt.Should().NotBeNull();

            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnRefunded");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_Enforced_ReturnNumber_IdempotencyKey()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            db.Returns.Add(Return.Create("RET-" + suffix, Return.SourcePosSale, Guid.NewGuid(),
                Guid.NewGuid(), null, "DAMAGED", Today, "key-" + suffix).Value!);
            await db.SaveChangesAsync();
        }

        // Same return number, different key.
        using (var db = _fixture.CreateDbContext())
        {
            db.Returns.Add(Return.Create("RET-" + suffix, Return.SourcePosSale, Guid.NewGuid(),
                Guid.NewGuid(), null, "DAMAGED", Today, "key-" + suffix + "-other").Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Same idempotency key, different number.
        using (var db = _fixture.CreateDbContext())
        {
            db.Returns.Add(Return.Create("RET-" + suffix + "-OTHER", Return.SourcePosSale, Guid.NewGuid(),
                Guid.NewGuid(), null, "DAMAGED", Today, "key-" + suffix).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_LineInspectionRefundExchangeNeedReturn()
    {
        var returnId = Guid.NewGuid();

        // A return line pointing at a return that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.ReturnLines.Add(ReturnLine.Create(returnId, Guid.NewGuid(), 1m, ReturnLine.Good).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // An inspection pointing at a return that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.Inspections.Add(Inspection.Create(returnId, Guid.NewGuid(), Inspection.Restock, null).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A refund pointing at a return that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.Refunds.Add(Refund.Create(returnId, 100m, Refund.Cash).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // An exchange pointing at a return that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.Exchanges.Add(Exchange.Create(returnId, Guid.NewGuid(), 1m, 0m).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var otherTenantId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var ret = Return.Create("RET-" + suffix, Return.SourcePosSale, Guid.NewGuid(),
                Guid.NewGuid(), null, "DAMAGED", Today, "key-" + suffix).Value!;
            db.Returns.Add(ret);
            await db.SaveChangesAsync();
            db.ReturnLines.Add(ReturnLine.Create(ret.Id, Guid.NewGuid(), 1m, ReturnLine.Good).Value!);
            await db.SaveChangesAsync();
        }

        // This tenant's context sees both rows.
        using (var db = _fixture.CreateDbContext())
        {
            var returns = await db.Returns.ToListAsync();
            returns.Should().Contain(r => r.ReturnNumber == "RET-" + suffix);
            var lines = await db.ReturnLines.ToListAsync();
            lines.Should().Contain(l => l.QtyReturned == 1m);
        }

        // Another tenant's context must not see this tenant's rows.
        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var returns = await otherDb.Returns.ToListAsync();
            returns.Should().BeEmpty();
            var lines = await otherDb.ReturnLines.ToListAsync();
            lines.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);
            var eventId = "ReturnReceived:" + Guid.NewGuid().ToString("N");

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
}

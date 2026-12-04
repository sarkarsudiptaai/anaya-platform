using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.GlAccounts;
using Anaya.Finance.Application.Commands.JournalEntries;
using Anaya.Finance.Application.Commands.Payables;
using Anaya.Finance.Application.Commands.Payments;
using Anaya.Finance.Application.Commands.Settlements;
using Anaya.Finance.Domain;
using Anaya.Finance.Infrastructure;
using Anaya.Finance.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>
/// Database-gated tests (skipped unless FINANCE_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (GL code per tenant, journal entry number per tenant, idempotency key
/// globally) and foreign keys are enforced by the database, the tenant
/// query filter hides other tenants' rows, and the real
/// <c>EfInboxStore</c> records an event id exactly once — the second
/// recording returns false.
///
/// The schema is sql/12_finance.sql (11 tables, schema "finance"), run by
/// Babi — never by EF migrations. These tests assume it is already applied
/// to the database FINANCE_TEST_CONNECTION points at.
/// </summary>
public sealed class FinanceDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public FinanceDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task GlAccount_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var code = "1000-" + Guid.NewGuid().ToString("N")[..8];
        Guid accountId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateGlAccountCommandHandler(
                new GlAccountRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateGlAccountCommand(new CreateGlAccountRequest(
                    code, "Cash", GlAccount.Asset, null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            accountId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var account = await db.GlAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
            account.Should().NotBeNull();
            account!.TenantId.Should().Be(_fixture.TenantId);
            account.Code.Should().Be(code);
            account.Status.Should().Be(GlAccount.Active);
            account.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == accountId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.GlAccountCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_RoundTrips_GlAccount_Journal_Post_Payable_Payment_Settlement()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var cashCode = "CASH-" + suffix;
        var revenueCode = "REV-" + suffix;
        var entryNumber = "JE-" + suffix;
        Guid cashId;
        Guid revenueId;
        Guid entryId;
        Guid payableId;
        Guid settlementId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var accounts = new GlAccountRepository(db);
            var entries = new JournalEntryRepository(db);
            var lines = new JournalLineRepository(db);
            var payables = new PayableRepository(db);
            var payments = new PaymentRepository(db);
            var settlements = new SettlementRepository(db);

            var cash = await new CreateGlAccountCommandHandler(accounts, db, outbox, tenant)
                .Handle(new CreateGlAccountCommand(new CreateGlAccountRequest(
                    cashCode, "Cash", GlAccount.Asset, null)),
                    CancellationToken.None);
            cash.IsSuccess.Should().BeTrue();
            cashId = cash.Value!.Id;

            var revenue = await new CreateGlAccountCommandHandler(accounts, db, outbox, tenant)
                .Handle(new CreateGlAccountCommand(new CreateGlAccountRequest(
                    revenueCode, "Sales", GlAccount.Revenue, null)),
                    CancellationToken.None);
            revenue.IsSuccess.Should().BeTrue();
            revenueId = revenue.Value!.Id;

            var entry = await new CreateJournalEntryCommandHandler(entries, db)
                .Handle(new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                    entryNumber, new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(),
                    "Day sale", "KEY-" + suffix)),
                    CancellationToken.None);
            entry.IsSuccess.Should().BeTrue();
            entryId = entry.Value!.Id;
            entry.Value.Status.Should().Be(JournalEntry.Draft);

            var debit = await new AddJournalLineCommandHandler(entries, lines, accounts, db)
                .Handle(new AddJournalLineCommand(entryId,
                    new AddJournalLineRequest(cashId, 330m, 0m)),
                    CancellationToken.None);
            debit.IsSuccess.Should().BeTrue();

            var credit = await new AddJournalLineCommandHandler(entries, lines, accounts, db)
                .Handle(new AddJournalLineCommand(entryId,
                    new AddJournalLineRequest(revenueId, 0m, 330m)),
                    CancellationToken.None);
            credit.IsSuccess.Should().BeTrue();

            var posted = await new PostJournalEntryCommandHandler(entries, lines, db, outbox, tenant)
                .Handle(new PostJournalEntryCommand(entryId), CancellationToken.None);
            posted.IsSuccess.Should().BeTrue();
            posted.Value!.Status.Should().Be(JournalEntry.Posted);

            var payable = await new CreatePayableCommandHandler(payables, db, outbox, tenant)
                .Handle(new CreatePayableCommand(new CreatePayableRequest(
                    Guid.NewGuid(), Guid.NewGuid(), 1780m, new DateOnly(2026, 12, 31))),
                    CancellationToken.None);
            payable.IsSuccess.Should().BeTrue();
            payableId = payable.Value!.Id;
            payable.Value.Status.Should().Be(Payable.Open);

            var firstPayment = await new CreatePaymentCommandHandler(
                    payments, payables, new ReceivableRepository(db), db, outbox, tenant)
                .Handle(new CreatePaymentCommand(new CreatePaymentRequest(
                    payableId, null, 1000m, Payment.Bank, DateTimeOffset.UtcNow, "NEFT-1")),
                    CancellationToken.None);
            firstPayment.IsSuccess.Should().BeTrue();

            var secondPayment = await new CreatePaymentCommandHandler(
                    payments, payables, new ReceivableRepository(db), db, outbox, tenant)
                .Handle(new CreatePaymentCommand(new CreatePaymentRequest(
                    payableId, null, 780m, Payment.Bank, DateTimeOffset.UtcNow, "NEFT-2")),
                    CancellationToken.None);
            secondPayment.IsSuccess.Should().BeTrue();

            var settlement = await new CreateSettlementCommandHandler(settlements, db)
                .Handle(new CreateSettlementCommand(new CreateSettlementRequest(
                    new DateOnly(2026, 12, 4), "BANK", 5330m)),
                    CancellationToken.None);
            settlement.IsSuccess.Should().BeTrue();
            settlementId = settlement.Value!.Id;

            var completed = await new CompleteSettlementCommandHandler(
                    settlements, db, outbox, tenant)
                .Handle(new CompleteSettlementCommand(settlementId), CancellationToken.None);
            completed.IsSuccess.Should().BeTrue();
            completed.Value!.Status.Should().Be(Settlement.Completed);

            var reconciled = await new ReconcileSettlementCommandHandler(settlements, db)
                .Handle(new ReconcileSettlementCommand(settlementId), CancellationToken.None);
            reconciled.IsSuccess.Should().BeTrue();
            reconciled.Value!.Reconciled.Should().BeTrue();
        }

        // A fresh context re-reads the final states from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var entry = await db.JournalEntries.FirstOrDefaultAsync(e => e.Id == entryId);
            entry.Should().NotBeNull();
            entry!.Status.Should().Be(JournalEntry.Posted);
            entry.TenantId.Should().Be(_fixture.TenantId);

            var lines = await db.JournalLines
                .Where(l => l.JournalEntryId == entryId)
                .OrderBy(l => l.CreatedAt)
                .ToListAsync();
            lines.Should().HaveCount(2);
            lines[0].Debit.Should().Be(330m);
            lines[0].GlAccountId.Should().Be(cashId);
            lines[1].Credit.Should().Be(330m);
            lines[1].GlAccountId.Should().Be(revenueId);

            var payable = await db.Payables.FirstOrDefaultAsync(p => p.Id == payableId);
            payable.Should().NotBeNull();
            payable!.Status.Should().Be(Payable.Paid);

            var payments = await db.Payments
                .Where(p => p.PayableId == payableId)
                .OrderBy(p => p.CreatedAt)
                .ToListAsync();
            payments.Should().HaveCount(2);
            payments[0].Amount.Should().Be(1000m);
            payments[0].Reference.Should().Be("NEFT-1");
            payments[1].Amount.Should().Be(780m);

            var settlement = await db.Settlements.FirstOrDefaultAsync(s => s.Id == settlementId);
            settlement.Should().NotBeNull();
            settlement!.Status.Should().Be(Settlement.Completed);
            settlement.Reconciled.Should().BeTrue();

            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "GlAccountCreated");
            outboxRows.Should().Contain(e => e.EventType == "JournalEntryPosted");
            outboxRows.Should().Contain(e => e.EventType == "PayableCreated");
            outboxRows.Should().Contain(e => e.EventType == "PaymentRecorded");
            outboxRows.Should().Contain(e => e.EventType == "SettlementCompleted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_Enforced_GlCode_EntryNumber_IdempotencyKey()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var code = "1000-" + suffix;
        var entryNumber = "JE-" + suffix;
        var idempotencyKey = "KEY-" + suffix;

        // Same GL code, second account (same tenant).
        using (var db = _fixture.CreateDbContext())
        {
            db.GlAccounts.Add(GlAccount.Create(code, "Cash", GlAccount.Asset, null).Value!);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.GlAccounts.Add(GlAccount.Create(code, "Cash Again", GlAccount.Asset, null).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Same journal entry number, second entry (same tenant).
        using (var db = _fixture.CreateDbContext())
        {
            db.JournalEntries.Add(JournalEntry.Create(entryNumber,
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null).Value!);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.JournalEntries.Add(JournalEntry.Create(entryNumber,
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Same idempotency key, second entry with a different number —
        // the key is globally unique, not per tenant.
        using (var db = _fixture.CreateDbContext())
        {
            db.JournalEntries.Add(JournalEntry.Create("JE-A-" + suffix,
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, idempotencyKey).Value!);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.JournalEntries.Add(JournalEntry.Create("JE-B-" + suffix,
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, idempotencyKey).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_JournalLine_Payment_EntryDeleteRestricted()
    {
        var entryId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var payableId = Guid.NewGuid();

        // A journal line pointing at an entry that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.JournalLines.Add(JournalLine.Create(entryId, accountId, 100m, 0m).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A journal line pointing at a GL account that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            var entry = JournalEntry.Create("JE-" + Guid.NewGuid().ToString("N")[..8],
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null).Value!;
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();

            db.JournalLines.Add(JournalLine.Create(entry.Id, accountId, 100m, 0m).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A payment pointing at a payable that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.Payments.Add(Payment.Create(payableId, null, 100m, Payment.Cash,
                DateTimeOffset.UtcNow, null).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Deleting a journal entry that still has lines is refused
        // (Restrict) — the handler removes the lines first.
        using (var db = _fixture.CreateDbContext())
        {
            var entry = JournalEntry.Create("JE-" + Guid.NewGuid().ToString("N")[..8],
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null).Value!;
            var account = GlAccount.Create("1000-" + Guid.NewGuid().ToString("N")[..8],
                "Cash", GlAccount.Asset, null).Value!;
            db.JournalEntries.Add(entry);
            db.GlAccounts.Add(account);
            await db.SaveChangesAsync();
            db.JournalLines.Add(JournalLine.Create(entry.Id, account.Id, 100m, 0m).Value!);
            await db.SaveChangesAsync();

            db.JournalEntries.Remove(entry);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var code = "1000-" + Guid.NewGuid().ToString("N")[..8];
        var entryNumber = "JE-" + Guid.NewGuid().ToString("N")[..8];
        var otherTenantId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var account = GlAccount.Create(code, "Cash", GlAccount.Asset, null).Value!;
            db.GlAccounts.Add(account);
            await db.SaveChangesAsync();
            db.JournalEntries.Add(JournalEntry.Create(entryNumber,
                new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null).Value!);
            await db.SaveChangesAsync();
        }

        // This tenant's context sees both rows.
        using (var db = _fixture.CreateDbContext())
        {
            var accounts = await db.GlAccounts.ToListAsync();
            accounts.Should().Contain(a => a.Code == code);
            var entries = await db.JournalEntries.ToListAsync();
            entries.Should().Contain(e => e.EntryNumber == entryNumber);
        }

        // Another tenant's context must not see this tenant's rows.
        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var accounts = await otherDb.GlAccounts.ToListAsync();
            accounts.Should().BeEmpty();
            var entries = await otherDb.JournalEntries.ToListAsync();
            entries.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);
            var eventId = "JournalEntryPosted:" + Guid.NewGuid().ToString("N");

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

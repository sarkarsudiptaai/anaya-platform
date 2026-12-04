using Anaya.GST.Application;
using Anaya.GST.Application.Commands.EInvoices;
using Anaya.GST.Application.Commands.EWayBills;
using Anaya.GST.Application.Commands.GstFilings;
using Anaya.GST.Application.Commands.GstLedgerEntries;
using Anaya.GST.Application.Commands.ItcClaims;
using Anaya.GST.Application.Commands.Reconciliations;
using Anaya.GST.Domain;
using Anaya.GST.Infrastructure;
using Anaya.GST.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// Database-gated tests (skipped unless GST_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (filing per return type + period per tenant, e-invoice IRN per tenant,
/// e-way bill number per tenant) are enforced by the database, the tenant
/// query filter hides other tenants' rows, the ledger totals the ITC cap
/// reads are computed by the database, and the real
/// <c>EfInboxStore</c> records an event id exactly once — the second
/// recording returns false.
///
/// GST has no foreign keys inside its schema (sql/13_gst.sql carries only
/// unique indexes — cross-service references are plain uuids), so there is
/// no FK-enforcement fact here. The schema is sql/13_gst.sql (8 tables,
/// schema "gst"), run by Babi — never by EF migrations. These tests assume
/// it is already applied to the database GST_TEST_CONNECTION points at.
/// </summary>
public sealed class GstDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public GstDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task GstFiling_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        Guid filingId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateGstFilingCommandHandler(
                new GstFilingRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-11")),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            filingId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var filing = await db.GstFilings.FirstOrDefaultAsync(f => f.Id == filingId);
            filing.Should().NotBeNull();
            filing!.TenantId.Should().Be(_fixture.TenantId);
            filing.ReturnType.Should().Be("GSTR1");
            filing.Period.Should().Be("2026-11");
            filing.Status.Should().Be(GstFiling.Draft);
            filing.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == filingId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.GstFilingCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_RoundTrips_Filing_File_Ledger_ItcClaim_Reconciliation_Resolve()
    {
        Guid filingId;
        Guid claimId;
        Guid reconciliationId;
        var supplierInvoiceId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var filings = new GstFilingRepository(db);
            var ledger = new GstLedgerEntryRepository(db);
            var claims = new ItcClaimRepository(db);
            var reconciliations = new ReconciliationRepository(db);

            var filing = await new CreateGstFilingCommandHandler(filings, db, outbox, tenant)
                .Handle(new CreateGstFilingCommand(
                    new CreateGstFilingRequest("GSTR3B", "2026-11")),
                    CancellationToken.None);
            filing.IsSuccess.Should().BeTrue();
            filingId = filing.Value!.Id;

            var filed = await new FileGstFilingCommandHandler(filings, db, outbox, tenant)
                .Handle(new FileGstFilingCommand(filingId), CancellationToken.None);
            filed.IsSuccess.Should().BeTrue();
            filed.Value!.Status.Should().Be(GstFiling.Filed);
            filed.Value.FiledAt.Should().NotBeNull();

            var entry = await new CreateGstLedgerEntryCommandHandler(ledger, db, outbox, tenant)
                .Handle(new CreateGstLedgerEntryCommand(new CreateGstLedgerEntryRequest(
                    supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11")),
                    CancellationToken.None);
            entry.IsSuccess.Should().BeTrue();

            var claim = await new CreateItcClaimCommandHandler(claims, ledger, db, outbox, tenant)
                .Handle(new CreateItcClaimCommand(
                    new CreateItcClaimRequest(supplierInvoiceId, 600m)),
                    CancellationToken.None);
            claim.IsSuccess.Should().BeTrue();
            claimId = claim.Value!.Id;

            var run = await new CreateReconciliationCommandHandler(
                    reconciliations, db, outbox, tenant)
                .Handle(new CreateReconciliationCommand(
                    new CreateReconciliationRequest("GST", "2026-11")),
                    CancellationToken.None);
            run.IsSuccess.Should().BeTrue();
            reconciliationId = run.Value!.Id;

            var differed = await new MarkDifferenceReconciliationCommandHandler(
                    reconciliations, db, outbox, tenant)
                .Handle(new MarkDifferenceReconciliationCommand(reconciliationId,
                    new MarkDifferenceRequest(75m)), CancellationToken.None);
            differed.IsSuccess.Should().BeTrue();
            differed.Value!.Status.Should().Be(Reconciliation.Difference);
            differed.Value.DifferenceAmount.Should().Be(75m);

            var resolved = await new ResolveReconciliationCommandHandler(
                    reconciliations, db, outbox, tenant)
                .Handle(new ResolveReconciliationCommand(reconciliationId, Guid.NewGuid()),
                    CancellationToken.None);
            resolved.IsSuccess.Should().BeTrue();
            resolved.Value!.Status.Should().Be(Reconciliation.Matched);
            resolved.Value.DifferenceAmount.Should().Be(0m);
            resolved.Value.ResolvedBy.Should().NotBeNull();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var filing = await db.GstFilings.FirstOrDefaultAsync(f => f.Id == filingId);
            filing!.Status.Should().Be(GstFiling.Filed);

            var claim = await db.ItcClaims.FirstOrDefaultAsync(c => c.Id == claimId);
            claim!.Status.Should().Be(ItcClaim.Claimed);
            claim.ItcAmount.Should().Be(600m);

            var run = await db.Reconciliations.FirstOrDefaultAsync(r => r.Id == reconciliationId);
            run!.Status.Should().Be(Reconciliation.Matched);

            var eventTypes = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .Select(e => e.EventType)
                .ToListAsync();
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.GstFilingCreated));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.GstFilingSubmitted));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.GstLedgerEntryRecorded));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.ItcClaimed));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.ReconciliationCreated));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.ReconciliationDifferenceFound));
            eventTypes.Should().Contain(nameof(Anaya.Shared.Contracts.ReconciliationMatched));
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_EnforcedByDatabase()
    {
        // Filing: one per (return type, period) per tenant. The handler
        // returns 409 on the duplicate, but the database constraint is
        // what this proves — so the duplicate goes in directly, bypassing
        // the handler's ExistsAsync check.
        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateGstFilingCommandHandler(
                new GstFilingRepository(db), db,
                new OutboxWriter(db, tenant), tenant);
            var created = await handler.Handle(
                new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-11")),
                CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var duplicate = GstFiling.Create("GSTR1", "2026-11").Value!;
            db.GstFilings.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // E-invoice IRN unique per tenant.
        var irn = "IRN-" + Guid.NewGuid().ToString("N")[..8];
        using (var db = _fixture.CreateDbContext())
        {
            var invoice = EInvoice.Create(Guid.NewGuid(), irn, null, null).Value!;
            db.EInvoices.Add(invoice);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var duplicate = EInvoice.Create(Guid.NewGuid(), irn, null, null).Value!;
            db.EInvoices.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // E-way bill number unique per tenant.
        var ewbNumber = "EWB-" + Guid.NewGuid().ToString("N")[..8];
        using (var db = _fixture.CreateDbContext())
        {
            var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), ewbNumber, null, null).Value!;
            db.EWayBills.Add(bill);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var duplicate = EWayBill.Create("INVOICE", Guid.NewGuid(), ewbNumber, null, null).Value!;
            db.EWayBills.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        Guid filingId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateGstFilingCommandHandler(
                new GstFilingRepository(db), db,
                new OutboxWriter(db, tenant), tenant);
            var created = await handler.Handle(
                new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-11")),
                CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
            filingId = created.Value!.Id;
        }

        var otherTenant = Guid.NewGuid();
        using (var db = _fixture.CreateDbContext(otherTenant))
        {
            var rows = await db.GstFilings.ToListAsync();
            rows.Should().BeEmpty();

            var byId = await new GstFilingRepository(db).GetByIdAsync(filingId);
            byId.Should().BeNull();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var rows = await db.GstFilings.ToListAsync();
            rows.Should().ContainSingle(f => f.Id == filingId);
        }
    }

    [RequiresPostgres]
    public async Task LedgerTotals_SumPerDocument_ClaimedExcludesReversed()
    {
        var supplierInvoiceId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var ledger = new GstLedgerEntryRepository(db);
            var claims = new ItcClaimRepository(db);

            var first = await new CreateGstLedgerEntryCommandHandler(ledger, db, outbox, tenant)
                .Handle(new CreateGstLedgerEntryCommand(new CreateGstLedgerEntryRequest(
                    supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 400m, "2026-11")),
                    CancellationToken.None);
            first.IsSuccess.Should().BeTrue();

            var second = await new CreateGstLedgerEntryCommandHandler(ledger, db, outbox, tenant)
                .Handle(new CreateGstLedgerEntryCommand(new CreateGstLedgerEntryRequest(
                    supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 600m, "2026-11")),
                    CancellationToken.None);
            second.IsSuccess.Should().BeTrue();

            (await ledger.GetTotalItcClaimedAsync(supplierInvoiceId))
                .Should().Be(1000m);

            var claim = await new CreateItcClaimCommandHandler(claims, ledger, db, outbox, tenant)
                .Handle(new CreateItcClaimCommand(
                    new CreateItcClaimRequest(supplierInvoiceId, 600m)),
                    CancellationToken.None);
            claim.IsSuccess.Should().BeTrue();

            (await claims.GetTotalClaimedAsync(supplierInvoiceId)).Should().Be(600m);

            var reversed = await new ReverseItcClaimCommandHandler(claims, db, outbox, tenant)
                .Handle(new ReverseItcClaimCommand(claim.Value!.Id), CancellationToken.None);
            reversed.IsSuccess.Should().BeTrue();

            // A reversed claim no longer counts against the cap.
            (await claims.GetTotalClaimedAsync(supplierInvoiceId)).Should().Be(0m);
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using var db = _fixture.CreateDbContext();
        var store = new EfInboxStore(db);
        var eventId = "TestEvent:" + Guid.NewGuid().ToString("N");

        var first = await store.TryRecordAsync(eventId, _fixture.TenantId);
        first.Should().BeTrue();

        var second = await store.TryRecordAsync(eventId, _fixture.TenantId);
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

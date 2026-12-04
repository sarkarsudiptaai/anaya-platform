using System.Linq.Expressions;
using Anaya.GST.Application;
using Anaya.GST.Application.Commands.EInvoices;
using Anaya.GST.Application.Commands.EWayBills;
using Anaya.GST.Application.Commands.GstFilings;
using Anaya.GST.Application.Commands.GstLedgerEntries;
using Anaya.GST.Application.Commands.ItcClaims;
using Anaya.GST.Application.Commands.Reconciliations;
using Anaya.GST.Application.Queries.EInvoices;
using Anaya.GST.Application.Queries.EWayBills;
using Anaya.GST.Application.Queries.GstFilings;
using Anaya.GST.Application.Queries.GstLedgerEntries;
using Anaya.GST.Application.Queries.ItcClaims;
using Anaya.GST.Application.Queries.Reconciliations;
using Anaya.GST.Application.Repositories;
using Anaya.GST.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// Handler tests for the GST service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the filing lifecycle (DRAFT → FILED, filed returns are never edited or
/// deleted, one filing per return type + period per tenant), the e-invoice
/// lifecycle (GENERATED → CANCELLED, IRN unique per tenant when present),
/// the e-way bill lifecycle (ACTIVE → EXPIRED / CANCELLED, number unique
/// per tenant when present), the append-only ledger (amounts never
/// negative), the ITC cap (cumulative CLAIMED + this claim must not exceed
/// what the ledger states for the document; a reversed claim frees its
/// amount), and the reconciliation lifecycle (OPEN → MATCHED / DIFFERENCE
/// → MATCHED by a named person; a zero difference is a match, not a
/// difference), and that every outbox write forwards the entity's real id
/// (the Catalog v1 Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.GST.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (17): Create/Update/File/DeleteGstFiling, Create/Cancel
///     EInvoice, Create/Cancel/MarkExpiredEWayBill, CreateGstLedgerEntry,
///     Create/ReverseItcClaim, Create/MarkMatched/MarkDifference/Resolve/
///     DeleteReconciliation.
///   Queries (12): Get/List for all six aggregates, with the filters the
///     controllers pass (filings by return type / period / status;
///     e-invoices by invoice id / status; e-way bills by document type /
///     document id / status; ledger entries by document id / document type
///     / period; ITC claims by supplier invoice id / status;
///     reconciliations by recon type / period / status).
///   Consumers (0): GST publishes only — the tax legs arrive through this
///     API by operator/system calls, not by inbound events (a consumer on
///     Finance's JournalEntryPosted or POS's PosSaleCompleted would need
///     the tax-computation rules, and the DDL carries no rate table, no
///     HSN-rate mapping and no place-of-supply rule). IInboxStore exists
///     only because Infrastructure's EfInboxStore implements it (the
///     Warehouse lesson); the DB tests still prove it records exactly once.
///   Outbox events (13, Shared.Contracts): GstFilingCreated /
///     GstFilingSubmitted (aggregate "GstFiling"), EInvoiceIssued /
///     EInvoiceCancelled ("EInvoice"), EWayBillGenerated /
///     EWayBillCancelled / EWayBillExpired ("EWayBill"),
///     GstLedgerEntryRecorded ("GstLedgerEntry"), ItcClaimed /
///     ItcClaimReversed ("ItcClaim"), ReconciliationCreated /
///     ReconciliationMatched / ReconciliationDifferenceFound
///     ("Reconciliation"). No event on any update/delete, on the filing
///     delete, or on the reconciliation delete — those are bookkeeping, not
///     cross-service facts. ReconciliationMatched is emitted both by
///     MarkMatched (ResolvedBy null) and by Resolve (ResolvedBy set).
///   No idempotency keys anywhere in this service: no create carries one,
///     so there is no replay path and no IsReplay fact (unlike Finance's
///     CreateJournalEntry). A second filing for the same return type +
///     period, a second e-invoice with the same IRN, a second e-way bill
///     with the same number, and a second reconciliation for the same type
///     + period are all 409s, not replays. The reconciliation duplicate is
///     a handler-level convention — the DDL carries no unique constraint
///     on reconciliations, so there is no 23505 race fallback for it
///     (unlike filings, IRNs and e-way bill numbers, which do have one).
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. No test asserts entity
///     state after a failed command — it asserts the failure result
///     instead. A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // GST filings.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateGstFiling_Succeeds_EmitsGstFilingCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateGstFilingHandler().Handle(
            new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-11")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReturnType.Should().Be("GSTR1");
        result.Value.Period.Should().Be("2026-11");
        result.Value.Status.Should().Be(GstFiling.Draft);
        world.Filings.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("GstFiling");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(GstFilingCreated));
        var evt = (GstFilingCreated)payload;
        evt.GstFilingId.Should().Be(result.Value.Id);
        evt.ReturnType.Should().Be("GSTR1");
        evt.Period.Should().Be("2026-11");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateGstFiling_DuplicateReturnTypeAndPeriod_ReturnsConflict()
    {
        var world = new World();
        world.SeedFiling("GSTR1", "2026-11");

        var duplicate = await world.CreateGstFilingHandler().Handle(
            new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-11")),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Filings.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateGstFiling_DifferentPeriod_Succeeds()
    {
        var world = new World();
        world.SeedFiling("GSTR1", "2026-11");

        var result = await world.CreateGstFilingHandler().Handle(
            new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR1", "2026-12")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Filings.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateGstFiling_InvalidReturnType_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateGstFilingHandler().Handle(
            new CreateGstFilingCommand(new CreateGstFilingRequest("GSTR9", "2026-11")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Filings.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetGstFilingById_Found_ReturnsFiling()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR3B", "2026-11");

        var result = await world.GetGstFilingByIdHandler().Handle(
            new GetGstFilingByIdQuery(filing.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(filing.Id);
        result.Value.ReturnType.Should().Be("GSTR3B");
    }

    [Fact]
    public async Task GetGstFilingById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetGstFilingByIdHandler().Handle(
            new GetGstFilingByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListGstFilings_Filters_ByReturnTypePeriodAndStatus()
    {
        var world = new World();
        var draft = world.SeedFiling("GSTR1", "2026-11");
        world.SeedFiling("GSTR3B", "2026-11");
        var filed = world.SeedFiling("GSTR1", "2026-12");
        filed.File();

        var byType = await world.ListGstFilingsHandler().Handle(
            new ListGstFilingsQuery(new PaginationParams(1, 20), "GSTR1", null, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListGstFilingsHandler().Handle(
            new ListGstFilingsQuery(new PaginationParams(1, 20), null, "2026-11", null),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(2);

        var byStatus = await world.ListGstFilingsHandler().Handle(
            new ListGstFilingsQuery(new PaginationParams(1, 20), null, null, "FILED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == filed.Id);
        _ = draft;
    }

    [Fact]
    public async Task UpdateGstFiling_Draft_Succeeds()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");

        var result = await world.UpdateGstFilingHandler().Handle(
            new UpdateGstFilingCommand(filing.Id, new UpdateGstFilingRequest("2026-12")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-12");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateGstFiling_Filed_ReturnsValidationFailure()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");
        filing.File();

        var result = await world.UpdateGstFilingHandler().Handle(
            new UpdateGstFilingCommand(filing.Id, new UpdateGstFilingRequest("2026-12")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateGstFiling_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateGstFilingHandler().Handle(
            new UpdateGstFilingCommand(Guid.NewGuid(), new UpdateGstFilingRequest("2026-12")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task FileGstFiling_Draft_Succeeds_EmitsGstFilingSubmitted()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");

        var result = await world.FileGstFilingHandler().Handle(
            new FileGstFilingCommand(filing.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GstFiling.Filed);
        result.Value.FiledAt.Should().NotBeNull();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("GstFiling");
        aggregateId.Should().Be(filing.Id);
        eventType.Should().Be(nameof(GstFilingSubmitted));
        var evt = (GstFilingSubmitted)payload;
        evt.GstFilingId.Should().Be(filing.Id);
        evt.FiledAt.Should().Be(result.Value.FiledAt!.Value);
    }

    [Fact]
    public async Task FileGstFiling_Twice_ReturnsValidationFailure()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");
        filing.File();
        world.Outbox.Written.Clear();

        var result = await world.FileGstFilingHandler().Handle(
            new FileGstFilingCommand(filing.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task FileGstFiling_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.FileGstFilingHandler().Handle(
            new FileGstFilingCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteGstFiling_Draft_Succeeds_NoEvent()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");

        var result = await world.DeleteGstFilingHandler().Handle(
            new DeleteGstFilingCommand(filing.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Filings.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteGstFiling_Filed_ReturnsConflict()
    {
        var world = new World();
        var filing = world.SeedFiling("GSTR1", "2026-11");
        filing.File();

        var result = await world.DeleteGstFilingHandler().Handle(
            new DeleteGstFilingCommand(filing.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Filings.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteGstFiling_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteGstFilingHandler().Handle(
            new DeleteGstFilingCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // E-invoices.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateEInvoice_Succeeds_EmitsEInvoiceIssued_WithRealId()
    {
        var world = new World();
        var invoiceId = Guid.NewGuid();

        var result = await world.CreateEInvoiceHandler().Handle(
            new CreateEInvoiceCommand(new CreateEInvoiceRequest(invoiceId, "IRN-1",
                "ACK-1", new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.InvoiceId.Should().Be(invoiceId);
        result.Value.Irn.Should().Be("IRN-1");
        result.Value.Status.Should().Be(EInvoice.Generated);
        world.EInvoices.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("EInvoice");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(EInvoiceIssued));
        var evt = (EInvoiceIssued)payload;
        evt.EInvoiceId.Should().Be(result.Value.Id);
        evt.InvoiceId.Should().Be(invoiceId);
        evt.Irn.Should().Be("IRN-1");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateEInvoice_DuplicateIrn_ReturnsConflict()
    {
        var world = new World();
        world.SeedEInvoice(Guid.NewGuid(), "IRN-1");

        var duplicate = await world.CreateEInvoiceHandler().Handle(
            new CreateEInvoiceCommand(new CreateEInvoiceRequest(Guid.NewGuid(), "IRN-1",
                null, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.EInvoices.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateEInvoice_TwoWithoutIrn_BothSucceed()
    {
        var world = new World();

        var first = await world.CreateEInvoiceHandler().Handle(
            new CreateEInvoiceCommand(new CreateEInvoiceRequest(Guid.NewGuid(), null,
                null, null)),
            CancellationToken.None);
        var second = await world.CreateEInvoiceHandler().Handle(
            new CreateEInvoiceCommand(new CreateEInvoiceRequest(Guid.NewGuid(), null,
                null, null)),
            CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        world.EInvoices.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateEInvoice_EmptyInvoiceId_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateEInvoiceHandler().Handle(
            new CreateEInvoiceCommand(new CreateEInvoiceRequest(Guid.Empty, "IRN-1",
                null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.EInvoices.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetEInvoiceById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetEInvoiceByIdHandler().Handle(
            new GetEInvoiceByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListEInvoices_Filters_ByInvoiceIdAndStatus()
    {
        var world = new World();
        var invoiceId = Guid.NewGuid();
        var first = world.SeedEInvoice(invoiceId, "IRN-1");
        world.SeedEInvoice(Guid.NewGuid(), "IRN-2");
        first.Cancel();

        var byInvoice = await world.ListEInvoicesHandler().Handle(
            new ListEInvoicesQuery(new PaginationParams(1, 20), invoiceId, null),
            CancellationToken.None);
        byInvoice.Value!.Total.Should().Be(1);

        var byStatus = await world.ListEInvoicesHandler().Handle(
            new ListEInvoicesQuery(new PaginationParams(1, 20), null, "CANCELLED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == first.Id);
    }

    [Fact]
    public async Task CancelEInvoice_Generated_Succeeds_EmitsEInvoiceCancelled()
    {
        var world = new World();
        var invoice = world.SeedEInvoice(Guid.NewGuid(), "IRN-1");

        var result = await world.CancelEInvoiceHandler().Handle(
            new CancelEInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(EInvoice.Cancelled);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("EInvoice");
        aggregateId.Should().Be(invoice.Id);
        eventType.Should().Be(nameof(EInvoiceCancelled));
        var evt = (EInvoiceCancelled)payload;
        evt.EInvoiceId.Should().Be(invoice.Id);
        evt.InvoiceId.Should().Be(invoice.InvoiceId);
    }

    [Fact]
    public async Task CancelEInvoice_Twice_ReturnsValidationFailure()
    {
        var world = new World();
        var invoice = world.SeedEInvoice(Guid.NewGuid(), "IRN-1");
        invoice.Cancel();
        world.Outbox.Written.Clear();

        var result = await world.CancelEInvoiceHandler().Handle(
            new CancelEInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelEInvoice_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelEInvoiceHandler().Handle(
            new CancelEInvoiceCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // E-way bills.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateEWayBill_Succeeds_EmitsEWayBillGenerated_WithRealId()
    {
        var world = new World();
        var documentId = Guid.NewGuid();

        var result = await world.CreateEWayBillHandler().Handle(
            new CreateEWayBillCommand(new CreateEWayBillRequest("INVOICE", documentId,
                "EWB-1", null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.DocumentType.Should().Be("INVOICE");
        result.Value.DocumentId.Should().Be(documentId);
        result.Value.EwbNumber.Should().Be("EWB-1");
        result.Value.Status.Should().Be(EWayBill.Active);
        world.Bills.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("EWayBill");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(EWayBillGenerated));
        var evt = (EWayBillGenerated)payload;
        evt.EWayBillId.Should().Be(result.Value.Id);
        evt.DocumentType.Should().Be("INVOICE");
        evt.DocumentId.Should().Be(documentId);
        evt.EwbNumber.Should().Be("EWB-1");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateEWayBill_DuplicateNumber_ReturnsConflict()
    {
        var world = new World();
        world.SeedEWayBill("INVOICE", Guid.NewGuid(), "EWB-1");

        var duplicate = await world.CreateEWayBillHandler().Handle(
            new CreateEWayBillCommand(new CreateEWayBillRequest("INVOICE", Guid.NewGuid(),
                "EWB-1", null, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Bills.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateEWayBill_TwoWithoutNumber_BothSucceed()
    {
        var world = new World();

        var first = await world.CreateEWayBillHandler().Handle(
            new CreateEWayBillCommand(new CreateEWayBillRequest("INVOICE", Guid.NewGuid(),
                null, null, null)),
            CancellationToken.None);
        var second = await world.CreateEWayBillHandler().Handle(
            new CreateEWayBillCommand(new CreateEWayBillRequest("INVOICE", Guid.NewGuid(),
                null, null, null)),
            CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        world.Bills.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateEWayBill_InvalidWindow_ReturnsValidationFailure()
    {
        var world = new World();
        var from = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

        var result = await world.CreateEWayBillHandler().Handle(
            new CreateEWayBillCommand(new CreateEWayBillRequest("INVOICE", Guid.NewGuid(),
                "EWB-1", from, to)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Bills.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetEWayBillById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetEWayBillByIdHandler().Handle(
            new GetEWayBillByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListEWayBills_Filters_ByDocumentTypeDocumentIdAndStatus()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        var first = world.SeedEWayBill("INVOICE", documentId, "EWB-1");
        world.SeedEWayBill("DELIVERY", Guid.NewGuid(), "EWB-2");
        first.MarkExpired();

        var byType = await world.ListEWayBillsHandler().Handle(
            new ListEWayBillsQuery(new PaginationParams(1, 20), "INVOICE", null, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(1);

        var byDocument = await world.ListEWayBillsHandler().Handle(
            new ListEWayBillsQuery(new PaginationParams(1, 20), null, documentId, null),
            CancellationToken.None);
        byDocument.Value!.Total.Should().Be(1);

        var byStatus = await world.ListEWayBillsHandler().Handle(
            new ListEWayBillsQuery(new PaginationParams(1, 20), null, null, "EXPIRED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == first.Id);
    }

    [Fact]
    public async Task CancelEWayBill_Active_Succeeds_EmitsEWayBillCancelled()
    {
        var world = new World();
        var bill = world.SeedEWayBill("INVOICE", Guid.NewGuid(), "EWB-1");

        var result = await world.CancelEWayBillHandler().Handle(
            new CancelEWayBillCommand(bill.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(EWayBill.Cancelled);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("EWayBill");
        aggregateId.Should().Be(bill.Id);
        eventType.Should().Be(nameof(EWayBillCancelled));
        var evt = (EWayBillCancelled)payload;
        evt.EWayBillId.Should().Be(bill.Id);
        evt.DocumentType.Should().Be("INVOICE");
    }

    [Fact]
    public async Task CancelEWayBill_Expired_ReturnsValidationFailure()
    {
        var world = new World();
        var bill = world.SeedEWayBill("INVOICE", Guid.NewGuid(), "EWB-1");
        bill.MarkExpired();
        world.Outbox.Written.Clear();

        var result = await world.CancelEWayBillHandler().Handle(
            new CancelEWayBillCommand(bill.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelEWayBill_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelEWayBillHandler().Handle(
            new CancelEWayBillCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkExpiredEWayBill_Active_Succeeds_EmitsEWayBillExpired()
    {
        var world = new World();
        var bill = world.SeedEWayBill("INVOICE", Guid.NewGuid(), "EWB-1");

        var result = await world.MarkExpiredEWayBillHandler().Handle(
            new MarkExpiredEWayBillCommand(bill.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(EWayBill.Expired);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("EWayBill");
        aggregateId.Should().Be(bill.Id);
        eventType.Should().Be(nameof(EWayBillExpired));
        var evt = (EWayBillExpired)payload;
        evt.EWayBillId.Should().Be(bill.Id);
        evt.DocumentId.Should().Be(bill.DocumentId);
    }

    [Fact]
    public async Task MarkExpiredEWayBill_Cancelled_ReturnsValidationFailure()
    {
        var world = new World();
        var bill = world.SeedEWayBill("INVOICE", Guid.NewGuid(), "EWB-1");
        bill.Cancel();

        var result = await world.MarkExpiredEWayBillHandler().Handle(
            new MarkExpiredEWayBillCommand(bill.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkExpiredEWayBill_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkExpiredEWayBillHandler().Handle(
            new MarkExpiredEWayBillCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // GST ledger entries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateGstLedgerEntry_Succeeds_EmitsGstLedgerEntryRecorded_WithRealId()
    {
        var world = new World();
        var documentId = Guid.NewGuid();

        var result = await world.CreateGstLedgerEntryHandler().Handle(
            new CreateGstLedgerEntryCommand(new CreateGstLedgerEntryRequest(documentId,
                "SALE_INVOICE", 90m, 90m, 0m, 180m, "2026-11")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.DocumentId.Should().Be(documentId);
        result.Value.Cgst.Should().Be(90m);
        result.Value.Sgst.Should().Be(90m);
        result.Value.Igst.Should().Be(0m);
        result.Value.ItcClaimed.Should().Be(180m);
        world.Ledger.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("GstLedgerEntry");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(GstLedgerEntryRecorded));
        var evt = (GstLedgerEntryRecorded)payload;
        evt.GstLedgerEntryId.Should().Be(result.Value.Id);
        evt.DocumentType.Should().Be("SALE_INVOICE");
        evt.DocumentId.Should().Be(documentId);
        evt.Cgst.Should().Be(90m);
        evt.Sgst.Should().Be(90m);
        evt.Igst.Should().Be(0m);
        evt.ItcClaimed.Should().Be(180m);
        evt.Period.Should().Be("2026-11");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateGstLedgerEntry_NegativeAmount_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateGstLedgerEntryHandler().Handle(
            new CreateGstLedgerEntryCommand(new CreateGstLedgerEntryRequest(Guid.NewGuid(),
                "SALE_INVOICE", -1m, 90m, 0m, 0m, "2026-11")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Ledger.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetGstLedgerEntryById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetGstLedgerEntryByIdHandler().Handle(
            new GetGstLedgerEntryByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListGstLedgerEntries_Filters_ByDocumentIdDocumentTypeAndPeriod()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        var first = world.SeedLedgerEntry(documentId, "SALE_INVOICE", 90m, 90m, 0m, 0m, "2026-11");
        world.SeedLedgerEntry(Guid.NewGuid(), "PURCHASE_INVOICE", 0m, 0m, 180m, 180m, "2026-11");
        var december = world.SeedLedgerEntry(Guid.NewGuid(), "SALE_INVOICE", 45m, 45m, 0m, 0m, "2026-12");

        var byDocument = await world.ListGstLedgerEntriesHandler().Handle(
            new ListGstLedgerEntriesQuery(new PaginationParams(1, 20), documentId, null, null),
            CancellationToken.None);
        byDocument.Value!.Total.Should().Be(1);

        var byType = await world.ListGstLedgerEntriesHandler().Handle(
            new ListGstLedgerEntriesQuery(new PaginationParams(1, 20), null, "SALE_INVOICE", null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListGstLedgerEntriesHandler().Handle(
            new ListGstLedgerEntriesQuery(new PaginationParams(1, 20), null, null, "2026-12"),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(1);
        byPeriod.Value.Items.Should().ContainSingle(i => i.Id == december.Id);
        _ = first;
    }

    // ------------------------------------------------------------------
    // ITC claims.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateItcClaim_WithinLedger_Succeeds_EmitsItcClaimed_WithRealId()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var result = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 600m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SupplierInvoiceId.Should().Be(supplierInvoiceId);
        result.Value.ItcAmount.Should().Be(600m);
        result.Value.Status.Should().Be(ItcClaim.Claimed);
        world.Claims.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ItcClaim");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ItcClaimed));
        var evt = (ItcClaimed)payload;
        evt.ItcClaimId.Should().Be(result.Value.Id);
        evt.SupplierInvoiceId.Should().Be(supplierInvoiceId);
        evt.ItcAmount.Should().Be(600m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateItcClaim_ExactlyAtLedger_Succeeds()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var result = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 1000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateItcClaim_NoLedgerEntry_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(Guid.NewGuid(), 100m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Claims.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateItcClaim_AboveLedger_ReturnsValidationFailure()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var result = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 1000.01m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Claims.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateItcClaim_CumulativeAboveLedger_ReturnsValidationFailure()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var first = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 600m)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 500m)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        world.Claims.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateItcClaim_AfterReversal_FreesAmount()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var first = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 600m)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var reversed = await world.ReverseItcClaimHandler().Handle(
            new ReverseItcClaimCommand(first.Value!.Id), CancellationToken.None);
        reversed.IsSuccess.Should().BeTrue();

        var second = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 600m)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        world.Claims.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateItcClaim_ZeroAmount_ReturnsValidationFailure()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        world.SeedLedgerEntry(supplierInvoiceId, "PURCHASE_INVOICE", 0m, 0m, 0m, 1000m, "2026-11");

        var result = await world.CreateItcClaimHandler().Handle(
            new CreateItcClaimCommand(new CreateItcClaimRequest(supplierInvoiceId, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ReverseItcClaim_Claimed_Succeeds_EmitsItcClaimReversed()
    {
        var world = new World();
        var claim = world.SeedItcClaim(Guid.NewGuid(), 600m);

        var result = await world.ReverseItcClaimHandler().Handle(
            new ReverseItcClaimCommand(claim.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ItcClaim.Reversed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ItcClaim");
        aggregateId.Should().Be(claim.Id);
        eventType.Should().Be(nameof(ItcClaimReversed));
        var evt = (ItcClaimReversed)payload;
        evt.ItcClaimId.Should().Be(claim.Id);
        evt.SupplierInvoiceId.Should().Be(claim.SupplierInvoiceId);
        evt.ItcAmount.Should().Be(600m);
    }

    [Fact]
    public async Task ReverseItcClaim_Twice_ReturnsValidationFailure()
    {
        var world = new World();
        var claim = world.SeedItcClaim(Guid.NewGuid(), 600m);
        claim.Reverse();
        world.Outbox.Written.Clear();

        var result = await world.ReverseItcClaimHandler().Handle(
            new ReverseItcClaimCommand(claim.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReverseItcClaim_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ReverseItcClaimHandler().Handle(
            new ReverseItcClaimCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetItcClaimById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetItcClaimByIdHandler().Handle(
            new GetItcClaimByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListItcClaims_Filters_BySupplierInvoiceIdAndStatus()
    {
        var world = new World();
        var supplierInvoiceId = Guid.NewGuid();
        var first = world.SeedItcClaim(supplierInvoiceId, 600m);
        world.SeedItcClaim(Guid.NewGuid(), 100m);
        first.Reverse();

        var byInvoice = await world.ListItcClaimsHandler().Handle(
            new ListItcClaimsQuery(new PaginationParams(1, 20), supplierInvoiceId, null),
            CancellationToken.None);
        byInvoice.Value!.Total.Should().Be(1);

        var byStatus = await world.ListItcClaimsHandler().Handle(
            new ListItcClaimsQuery(new PaginationParams(1, 20), null, "REVERSED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == first.Id);
    }

    // ------------------------------------------------------------------
    // Reconciliations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReconciliation_Succeeds_EmitsReconciliationCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateReconciliationHandler().Handle(
            new CreateReconciliationCommand(new CreateReconciliationRequest("GST", "2026-11")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReconType.Should().Be("GST");
        result.Value.Period.Should().Be("2026-11");
        result.Value.Status.Should().Be(Reconciliation.Open);
        result.Value.DifferenceAmount.Should().Be(0m);
        world.Reconciliations.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Reconciliation");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ReconciliationCreated));
        var evt = (ReconciliationCreated)payload;
        evt.ReconciliationId.Should().Be(result.Value.Id);
        evt.ReconType.Should().Be("GST");
        evt.Period.Should().Be("2026-11");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateReconciliation_DuplicateTypeAndPeriod_ReturnsConflict()
    {
        var world = new World();
        world.SeedReconciliation("GST", "2026-11");

        var duplicate = await world.CreateReconciliationHandler().Handle(
            new CreateReconciliationCommand(new CreateReconciliationRequest("GST", "2026-11")),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Reconciliations.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateReconciliation_InvalidReconType_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateReconciliationHandler().Handle(
            new CreateReconciliationCommand(new CreateReconciliationRequest("CASH", "2026-11")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Reconciliations.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetReconciliationById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetReconciliationByIdHandler().Handle(
            new GetReconciliationByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListReconciliations_Filters_ByReconTypePeriodAndStatus()
    {
        var world = new World();
        var first = world.SeedReconciliation("GST", "2026-11");
        world.SeedReconciliation("BANK", "2026-11");
        world.SeedReconciliation("GST", "2026-12");
        first.MarkMatched();

        var byType = await world.ListReconciliationsHandler().Handle(
            new ListReconciliationsQuery(new PaginationParams(1, 20), "GST", null, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListReconciliationsHandler().Handle(
            new ListReconciliationsQuery(new PaginationParams(1, 20), null, "2026-11", null),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(2);

        var byStatus = await world.ListReconciliationsHandler().Handle(
            new ListReconciliationsQuery(new PaginationParams(1, 20), null, null, "MATCHED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == first.Id);
    }

    [Fact]
    public async Task MarkMatchedReconciliation_Open_Succeeds_EmitsReconciliationMatched_NoResolver()
    {
        var world = new World();
        var run = world.SeedReconciliation("GST", "2026-11");

        var result = await world.MarkMatchedReconciliationHandler().Handle(
            new MarkMatchedReconciliationCommand(run.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Reconciliation.Matched);
        result.Value.DifferenceAmount.Should().Be(0m);
        result.Value.ResolvedBy.Should().BeNull();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Reconciliation");
        aggregateId.Should().Be(run.Id);
        eventType.Should().Be(nameof(ReconciliationMatched));
        var evt = (ReconciliationMatched)payload;
        evt.ReconciliationId.Should().Be(run.Id);
        evt.ResolvedBy.Should().BeNull();
    }

    [Fact]
    public async Task MarkMatchedReconciliation_Twice_ReturnsValidationFailure()
    {
        var world = new World();
        var run = world.SeedReconciliation("GST", "2026-11");
        run.MarkMatched();
        world.Outbox.Written.Clear();

        var result = await world.MarkMatchedReconciliationHandler().Handle(
            new MarkMatchedReconciliationCommand(run.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task MarkMatchedReconciliation_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkMatchedReconciliationHandler().Handle(
            new MarkMatchedReconciliationCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkDifferenceReconciliation_Open_Succeeds_EmitsDifferenceFound()
    {
        var world = new World();
        var run = world.SeedReconciliation("BANK", "2026-11");

        var result = await world.MarkDifferenceReconciliationHandler().Handle(
            new MarkDifferenceReconciliationCommand(run.Id, new MarkDifferenceRequest(125.50m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Reconciliation.Difference);
        result.Value.DifferenceAmount.Should().Be(125.50m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Reconciliation");
        aggregateId.Should().Be(run.Id);
        eventType.Should().Be(nameof(ReconciliationDifferenceFound));
        var evt = (ReconciliationDifferenceFound)payload;
        evt.ReconciliationId.Should().Be(run.Id);
        evt.ReconType.Should().Be("BANK");
        evt.Period.Should().Be("2026-11");
        evt.DifferenceAmount.Should().Be(125.50m);
    }

    [Fact]
    public async Task MarkDifferenceReconciliation_ZeroAmount_ReturnsValidationFailure()
    {
        var world = new World();
        var run = world.SeedReconciliation("BANK", "2026-11");

        var result = await world.MarkDifferenceReconciliationHandler().Handle(
            new MarkDifferenceReconciliationCommand(run.Id, new MarkDifferenceRequest(0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        run.Status.Should().Be(Reconciliation.Open);
    }

    [Fact]
    public async Task MarkDifferenceReconciliation_OnMatched_ReturnsValidationFailure()
    {
        var world = new World();
        var run = world.SeedReconciliation("BANK", "2026-11");
        run.MarkMatched();

        var result = await world.MarkDifferenceReconciliationHandler().Handle(
            new MarkDifferenceReconciliationCommand(run.Id, new MarkDifferenceRequest(10m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkDifferenceReconciliation_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkDifferenceReconciliationHandler().Handle(
            new MarkDifferenceReconciliationCommand(Guid.NewGuid(), new MarkDifferenceRequest(10m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ResolveReconciliation_Difference_Succeeds_EmitsMatched_WithResolver()
    {
        var world = new World();
        var run = world.SeedReconciliation("STOCK", "2026-11");
        run.MarkDifference(75m);
        var resolver = Guid.NewGuid();

        var result = await world.ResolveReconciliationHandler().Handle(
            new ResolveReconciliationCommand(run.Id, resolver), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Reconciliation.Matched);
        result.Value.DifferenceAmount.Should().Be(0m);
        result.Value.ResolvedBy.Should().Be(resolver);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Reconciliation");
        aggregateId.Should().Be(run.Id);
        eventType.Should().Be(nameof(ReconciliationMatched));
        var evt = (ReconciliationMatched)payload;
        evt.ReconciliationId.Should().Be(run.Id);
        evt.ResolvedBy.Should().Be(resolver);
    }

    [Fact]
    public async Task ResolveReconciliation_Open_ReturnsValidationFailure()
    {
        var world = new World();
        var run = world.SeedReconciliation("STOCK", "2026-11");

        var result = await world.ResolveReconciliationHandler().Handle(
            new ResolveReconciliationCommand(run.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ResolveReconciliation_Matched_ReturnsValidationFailure()
    {
        var world = new World();
        var run = world.SeedReconciliation("STOCK", "2026-11");
        run.MarkMatched();

        var result = await world.ResolveReconciliationHandler().Handle(
            new ResolveReconciliationCommand(run.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ResolveReconciliation_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ResolveReconciliationHandler().Handle(
            new ResolveReconciliationCommand(Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteReconciliation_Open_Succeeds_NoEvent()
    {
        var world = new World();
        var run = world.SeedReconciliation("GST", "2026-11");

        var result = await world.DeleteReconciliationHandler().Handle(
            new DeleteReconciliationCommand(run.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Reconciliations.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteReconciliation_Matched_ReturnsConflict()
    {
        var world = new World();
        var run = world.SeedReconciliation("GST", "2026-11");
        run.MarkMatched();

        var result = await world.DeleteReconciliationHandler().Handle(
            new DeleteReconciliationCommand(run.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Reconciliations.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteReconciliation_Difference_ReturnsConflict()
    {
        var world = new World();
        var run = world.SeedReconciliation("GST", "2026-11");
        run.MarkDifference(10m);

        var result = await world.DeleteReconciliationHandler().Handle(
            new DeleteReconciliationCommand(run.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task DeleteReconciliation_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteReconciliationHandler().Handle(
            new DeleteReconciliationCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeGstFilingRepository Filings { get; }
        public FakeEInvoiceRepository EInvoices { get; }
        public FakeEWayBillRepository Bills { get; }
        public FakeGstLedgerEntryRepository Ledger { get; }
        public FakeItcClaimRepository Claims { get; }
        public FakeReconciliationRepository Reconciliations { get; }

        public World()
        {
            Filings = new FakeGstFilingRepository(Db.Filings);
            EInvoices = new FakeEInvoiceRepository(Db.EInvoices);
            Bills = new FakeEWayBillRepository(Db.Bills);
            Ledger = new FakeGstLedgerEntryRepository(Db.Ledger);
            Claims = new FakeItcClaimRepository(Db.Claims);
            Reconciliations = new FakeReconciliationRepository(Db.Reconciliations);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Filings.Flush);
            Uow.RegisterFlush(EInvoices.Flush);
            Uow.RegisterFlush(Bills.Flush);
            Uow.RegisterFlush(Ledger.Flush);
            Uow.RegisterFlush(Claims.Flush);
            Uow.RegisterFlush(Reconciliations.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateGstFilingCommandHandler CreateGstFilingHandler() =>
            new(Filings, Uow, Outbox, Tenant);
        public UpdateGstFilingCommandHandler UpdateGstFilingHandler() =>
            new(Filings, Uow);
        public FileGstFilingCommandHandler FileGstFilingHandler() =>
            new(Filings, Uow, Outbox, Tenant);
        public DeleteGstFilingCommandHandler DeleteGstFilingHandler() =>
            new(Filings, Uow);

        public CreateEInvoiceCommandHandler CreateEInvoiceHandler() =>
            new(EInvoices, Uow, Outbox, Tenant);
        public CancelEInvoiceCommandHandler CancelEInvoiceHandler() =>
            new(EInvoices, Uow, Outbox, Tenant);

        public CreateEWayBillCommandHandler CreateEWayBillHandler() =>
            new(Bills, Uow, Outbox, Tenant);
        public CancelEWayBillCommandHandler CancelEWayBillHandler() =>
            new(Bills, Uow, Outbox, Tenant);
        public MarkExpiredEWayBillCommandHandler MarkExpiredEWayBillHandler() =>
            new(Bills, Uow, Outbox, Tenant);

        public CreateGstLedgerEntryCommandHandler CreateGstLedgerEntryHandler() =>
            new(Ledger, Uow, Outbox, Tenant);

        public CreateItcClaimCommandHandler CreateItcClaimHandler() =>
            new(Claims, Ledger, Uow, Outbox, Tenant);
        public ReverseItcClaimCommandHandler ReverseItcClaimHandler() =>
            new(Claims, Uow, Outbox, Tenant);

        public CreateReconciliationCommandHandler CreateReconciliationHandler() =>
            new(Reconciliations, Uow, Outbox, Tenant);
        public MarkMatchedReconciliationCommandHandler MarkMatchedReconciliationHandler() =>
            new(Reconciliations, Uow, Outbox, Tenant);
        public MarkDifferenceReconciliationCommandHandler MarkDifferenceReconciliationHandler() =>
            new(Reconciliations, Uow, Outbox, Tenant);
        public ResolveReconciliationCommandHandler ResolveReconciliationHandler() =>
            new(Reconciliations, Uow, Outbox, Tenant);
        public DeleteReconciliationCommandHandler DeleteReconciliationHandler() =>
            new(Reconciliations, Uow);

        public GetGstFilingByIdQueryHandler GetGstFilingByIdHandler() => new(Filings);
        public ListGstFilingsQueryHandler ListGstFilingsHandler() => new(Filings);
        public GetEInvoiceByIdQueryHandler GetEInvoiceByIdHandler() => new(EInvoices);
        public ListEInvoicesQueryHandler ListEInvoicesHandler() => new(EInvoices);
        public GetEWayBillByIdQueryHandler GetEWayBillByIdHandler() => new(Bills);
        public ListEWayBillsQueryHandler ListEWayBillsHandler() => new(Bills);
        public GetGstLedgerEntryByIdQueryHandler GetGstLedgerEntryByIdHandler() => new(Ledger);
        public ListGstLedgerEntriesQueryHandler ListGstLedgerEntriesHandler() => new(Ledger);
        public GetItcClaimByIdQueryHandler GetItcClaimByIdHandler() => new(Claims);
        public ListItcClaimsQueryHandler ListItcClaimsHandler() => new(Claims);
        public GetReconciliationByIdQueryHandler GetReconciliationByIdHandler() => new(Reconciliations);
        public ListReconciliationsQueryHandler ListReconciliationsHandler() => new(Reconciliations);

        // -- seeds ---------------------------------------------------------

        public GstFiling SeedFiling(string returnType, string period)
        {
            var filing = GstFiling.Create(returnType, period).Value!;
            Filings.Seed(filing);
            return filing;
        }

        public EInvoice SeedEInvoice(Guid invoiceId, string? irn)
        {
            var invoice = EInvoice.Create(invoiceId, irn, null, null).Value!;
            EInvoices.Seed(invoice);
            return invoice;
        }

        public EWayBill SeedEWayBill(string documentType, Guid documentId, string? ewbNumber)
        {
            var bill = EWayBill.Create(documentType, documentId, ewbNumber, null, null).Value!;
            Bills.Seed(bill);
            return bill;
        }

        public GstLedgerEntry SeedLedgerEntry(Guid documentId, string documentType,
            decimal cgst, decimal sgst, decimal igst, decimal itcClaimed, string period)
        {
            var entry = GstLedgerEntry.Create(documentId, documentType, cgst, sgst,
                igst, itcClaimed, period).Value!;
            Ledger.Seed(entry);
            return entry;
        }

        public ItcClaim SeedItcClaim(Guid supplierInvoiceId, decimal itcAmount)
        {
            var claim = ItcClaim.Create(supplierInvoiceId, itcAmount).Value!;
            Claims.Seed(claim);
            return claim;
        }

        public Reconciliation SeedReconciliation(string reconType, string period)
        {
            var run = Reconciliation.Create(reconType, period).Value!;
            Reconciliations.Seed(run);
            return run;
        }
    }
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups see the same rows the test seeded,
/// exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<GstFiling> Filings { get; } = new();
    public List<EInvoice> EInvoices { get; } = new();
    public List<EWayBill> Bills { get; } = new();
    public List<GstLedgerEntry> Ledger { get; } = new();
    public List<ItcClaim> Claims { get; } = new();
    public List<Reconciliation> Reconciliations { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. <see cref="Remove"/> takes
/// effect immediately (EF Core queries exclude Deleted entities), and
/// <see cref="Seed"/> bypasses staging for test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface — except
/// IGstLedgerEntryRepository and IItcClaimRepository, which add the totals
/// the ITC cap rule reads, implemented by summing the same in-memory store.
/// </summary>
internal sealed class FakeGstFilingRepository : InMemoryRepository<GstFiling>,
    IGstFilingRepository
{
    public FakeGstFilingRepository(List<GstFiling> store) : base(store)
    {
    }
}

internal sealed class FakeEInvoiceRepository : InMemoryRepository<EInvoice>,
    IEInvoiceRepository
{
    public FakeEInvoiceRepository(List<EInvoice> store) : base(store)
    {
    }
}

internal sealed class FakeEWayBillRepository : InMemoryRepository<EWayBill>,
    IEWayBillRepository
{
    public FakeEWayBillRepository(List<EWayBill> store) : base(store)
    {
    }
}

internal sealed class FakeGstLedgerEntryRepository : InMemoryRepository<GstLedgerEntry>,
    IGstLedgerEntryRepository
{
    public FakeGstLedgerEntryRepository(List<GstLedgerEntry> store) : base(store)
    {
    }

    public Task<decimal> GetTotalItcClaimedAsync(Guid documentId,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items
            .Where(e => e.DocumentId == documentId)
            .Sum(e => e.ItcClaimed));
    }
}

internal sealed class FakeItcClaimRepository : InMemoryRepository<ItcClaim>,
    IItcClaimRepository
{
    public FakeItcClaimRepository(List<ItcClaim> store) : base(store)
    {
    }

    public Task<decimal> GetTotalClaimedAsync(Guid supplierInvoiceId,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items
            .Where(c => c.SupplierInvoiceId == supplierInvoiceId
                && c.Status == ItcClaim.Claimed)
            .Sum(c => c.ItcAmount));
    }
}

internal sealed class FakeReconciliationRepository : InMemoryRepository<Reconciliation>,
    IReconciliationRepository
{
    public FakeReconciliationRepository(List<Reconciliation> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}

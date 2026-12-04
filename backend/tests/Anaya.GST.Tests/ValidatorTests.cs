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
using Anaya.GST.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// One valid + one invalid case per validator (17 commands + 12 queries =
/// 29). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients. Paging rules report
/// "Paging.Page" / "Paging.PageSize".
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreateGstFilingRequest ValidFilingRequest() =>
        new("GSTR1", "2026-11");

    private static CreateEInvoiceRequest ValidEInvoiceRequest() =>
        new(Guid.NewGuid(), "IRN-1", "ACK-1", null);

    private static CreateEWayBillRequest ValidEWayBillRequest() =>
        new("INVOICE", Guid.NewGuid(), "EWB-1", null, null);

    private static CreateGstLedgerEntryRequest ValidLedgerRequest() =>
        new(Guid.NewGuid(), "SALE_INVOICE", 90m, 90m, 0m, 0m, "2026-11");

    private static CreateItcClaimRequest ValidItcClaimRequest() =>
        new(Guid.NewGuid(), 600m);

    private static CreateReconciliationRequest ValidReconciliationRequest() =>
        new("GST", "2026-11");

    // ------------------------------------------------------------------
    // GST filing commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateGstFiling_Valid_And_Invalid()
    {
        var validator = new CreateGstFilingCommandValidator();
        Valid(validator, new CreateGstFilingCommand(ValidFilingRequest()));

        Invalid(validator, new CreateGstFilingCommand(ValidFilingRequest() with
            { ReturnType = "" }), "Request.ReturnType");
        Invalid(validator, new CreateGstFilingCommand(ValidFilingRequest() with
            { ReturnType = new string('R', 33) }), "Request.ReturnType");
        Invalid(validator, new CreateGstFilingCommand(ValidFilingRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreateGstFilingCommand(ValidFilingRequest() with
            { Period = new string('P', 33) }), "Request.Period");
    }

    [Fact]
    public void UpdateGstFiling_Valid_And_Invalid()
    {
        var validator = new UpdateGstFilingCommandValidator();
        Valid(validator, new UpdateGstFilingCommand(Guid.NewGuid(),
            new UpdateGstFilingRequest("2026-12")));

        Invalid(validator, new UpdateGstFilingCommand(Guid.Empty,
            new UpdateGstFilingRequest("2026-12")), "GstFilingId");
        Invalid(validator, new UpdateGstFilingCommand(Guid.NewGuid(),
            new UpdateGstFilingRequest("")), "Request.Period");
        Invalid(validator, new UpdateGstFilingCommand(Guid.NewGuid(),
            new UpdateGstFilingRequest(new string('P', 33))), "Request.Period");
    }

    [Fact]
    public void FileGstFiling_Valid_And_Invalid()
    {
        var validator = new FileGstFilingCommandValidator();
        Valid(validator, new FileGstFilingCommand(Guid.NewGuid()));

        Invalid(validator, new FileGstFilingCommand(Guid.Empty), "GstFilingId");
    }

    [Fact]
    public void DeleteGstFiling_Valid_And_Invalid()
    {
        var validator = new DeleteGstFilingCommandValidator();
        Valid(validator, new DeleteGstFilingCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteGstFilingCommand(Guid.Empty), "GstFilingId");
    }

    // ------------------------------------------------------------------
    // E-invoice commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateEInvoice_Valid_And_Invalid()
    {
        var validator = new CreateEInvoiceCommandValidator();
        Valid(validator, new CreateEInvoiceCommand(ValidEInvoiceRequest()));

        Invalid(validator, new CreateEInvoiceCommand(ValidEInvoiceRequest() with
            { InvoiceId = Guid.Empty }), "Request.InvoiceId");
        Invalid(validator, new CreateEInvoiceCommand(ValidEInvoiceRequest() with
            { Irn = new string('I', 65) }), "Request.Irn");
        Invalid(validator, new CreateEInvoiceCommand(ValidEInvoiceRequest() with
            { AckNumber = new string('A', 65) }), "Request.AckNumber");
    }

    [Fact]
    public void CancelEInvoice_Valid_And_Invalid()
    {
        var validator = new CancelEInvoiceCommandValidator();
        Valid(validator, new CancelEInvoiceCommand(Guid.NewGuid()));

        Invalid(validator, new CancelEInvoiceCommand(Guid.Empty), "EInvoiceId");
    }

    // ------------------------------------------------------------------
    // E-way bill commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateEWayBill_Valid_And_Invalid()
    {
        var validator = new CreateEWayBillCommandValidator();
        Valid(validator, new CreateEWayBillCommand(ValidEWayBillRequest()));

        Invalid(validator, new CreateEWayBillCommand(ValidEWayBillRequest() with
            { DocumentType = "" }), "Request.DocumentType");
        Invalid(validator, new CreateEWayBillCommand(ValidEWayBillRequest() with
            { DocumentType = new string('D', 65) }), "Request.DocumentType");
        Invalid(validator, new CreateEWayBillCommand(ValidEWayBillRequest() with
            { DocumentId = Guid.Empty }), "Request.DocumentId");
        Invalid(validator, new CreateEWayBillCommand(ValidEWayBillRequest() with
            { EwbNumber = new string('E', 65) }), "Request.EwbNumber");
    }

    [Fact]
    public void CancelEWayBill_Valid_And_Invalid()
    {
        var validator = new CancelEWayBillCommandValidator();
        Valid(validator, new CancelEWayBillCommand(Guid.NewGuid()));

        Invalid(validator, new CancelEWayBillCommand(Guid.Empty), "EWayBillId");
    }

    [Fact]
    public void MarkExpiredEWayBill_Valid_And_Invalid()
    {
        var validator = new MarkExpiredEWayBillCommandValidator();
        Valid(validator, new MarkExpiredEWayBillCommand(Guid.NewGuid()));

        Invalid(validator, new MarkExpiredEWayBillCommand(Guid.Empty), "EWayBillId");
    }

    // ------------------------------------------------------------------
    // GST ledger entry commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateGstLedgerEntry_Valid_And_Invalid()
    {
        var validator = new CreateGstLedgerEntryCommandValidator();
        Valid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest()));

        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { DocumentId = Guid.Empty }), "Request.DocumentId");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { DocumentType = "" }), "Request.DocumentType");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { DocumentType = new string('D', 65) }), "Request.DocumentType");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { Cgst = -1m }), "Request.Cgst");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { Sgst = -1m }), "Request.Sgst");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { Igst = -1m }), "Request.Igst");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { ItcClaimed = -1m }), "Request.ItcClaimed");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreateGstLedgerEntryCommand(ValidLedgerRequest() with
            { Period = new string('P', 33) }), "Request.Period");
    }

    // ------------------------------------------------------------------
    // ITC claim commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateItcClaim_Valid_And_Invalid()
    {
        var validator = new CreateItcClaimCommandValidator();
        Valid(validator, new CreateItcClaimCommand(ValidItcClaimRequest()));

        Invalid(validator, new CreateItcClaimCommand(ValidItcClaimRequest() with
            { SupplierInvoiceId = Guid.Empty }), "Request.SupplierInvoiceId");
        Invalid(validator, new CreateItcClaimCommand(ValidItcClaimRequest() with
            { ItcAmount = 0m }), "Request.ItcAmount");
        Invalid(validator, new CreateItcClaimCommand(ValidItcClaimRequest() with
            { ItcAmount = -10m }), "Request.ItcAmount");
    }

    [Fact]
    public void ReverseItcClaim_Valid_And_Invalid()
    {
        var validator = new ReverseItcClaimCommandValidator();
        Valid(validator, new ReverseItcClaimCommand(Guid.NewGuid()));

        Invalid(validator, new ReverseItcClaimCommand(Guid.Empty), "ItcClaimId");
    }

    // ------------------------------------------------------------------
    // Reconciliation commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReconciliation_Valid_And_Invalid()
    {
        var validator = new CreateReconciliationCommandValidator();
        Valid(validator, new CreateReconciliationCommand(ValidReconciliationRequest()));

        Invalid(validator, new CreateReconciliationCommand(ValidReconciliationRequest() with
            { ReconType = "" }), "Request.ReconType");
        Invalid(validator, new CreateReconciliationCommand(ValidReconciliationRequest() with
            { ReconType = new string('R', 33) }), "Request.ReconType");
        Invalid(validator, new CreateReconciliationCommand(ValidReconciliationRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreateReconciliationCommand(ValidReconciliationRequest() with
            { Period = new string('P', 33) }), "Request.Period");
    }

    [Fact]
    public void MarkMatchedReconciliation_Valid_And_Invalid()
    {
        var validator = new MarkMatchedReconciliationCommandValidator();
        Valid(validator, new MarkMatchedReconciliationCommand(Guid.NewGuid()));

        Invalid(validator, new MarkMatchedReconciliationCommand(Guid.Empty),
            "ReconciliationId");
    }

    [Fact]
    public void MarkDifferenceReconciliation_Valid_And_Invalid()
    {
        var validator = new MarkDifferenceReconciliationCommandValidator();
        Valid(validator, new MarkDifferenceReconciliationCommand(Guid.NewGuid(),
            new MarkDifferenceRequest(125.50m)));

        Invalid(validator, new MarkDifferenceReconciliationCommand(Guid.Empty,
            new MarkDifferenceRequest(125.50m)), "ReconciliationId");
        Invalid(validator, new MarkDifferenceReconciliationCommand(Guid.NewGuid(),
            new MarkDifferenceRequest(0m)), "Request.DifferenceAmount");
    }

    [Fact]
    public void ResolveReconciliation_Valid_And_Invalid()
    {
        var validator = new ResolveReconciliationCommandValidator();
        Valid(validator, new ResolveReconciliationCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ResolveReconciliationCommand(Guid.Empty, Guid.NewGuid()),
            "ReconciliationId");
        Invalid(validator, new ResolveReconciliationCommand(Guid.NewGuid(), Guid.Empty),
            "ResolvedBy");
    }

    [Fact]
    public void DeleteReconciliation_Valid_And_Invalid()
    {
        var validator = new DeleteReconciliationCommandValidator();
        Valid(validator, new DeleteReconciliationCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteReconciliationCommand(Guid.Empty), "ReconciliationId");
    }

    // ------------------------------------------------------------------
    // GST filing queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetGstFilingById_Valid_And_Invalid()
    {
        var validator = new GetGstFilingByIdQueryValidator();
        Valid(validator, new GetGstFilingByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetGstFilingByIdQuery(Guid.Empty), "GstFilingId");
    }

    [Fact]
    public void ListGstFilings_Valid_And_Invalid()
    {
        var validator = new ListGstFilingsQueryValidator();
        Valid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 20), "GSTR1", "2026-11", "FILED"));

        Invalid(validator, new ListGstFilingsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 20), "GSTR9", null, null), "ReturnType");
        Invalid(validator, new ListGstFilingsQuery(
            new PaginationParams(1, 20), null, null, "SUBMITTED"), "Status");
    }

    // ------------------------------------------------------------------
    // E-invoice queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetEInvoiceById_Valid_And_Invalid()
    {
        var validator = new GetEInvoiceByIdQueryValidator();
        Valid(validator, new GetEInvoiceByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetEInvoiceByIdQuery(Guid.Empty), "EInvoiceId");
    }

    [Fact]
    public void ListEInvoices_Valid_And_Invalid()
    {
        var validator = new ListEInvoicesQueryValidator();
        Valid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 20), null, null));
        Valid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), "CANCELLED"));

        Invalid(validator, new ListEInvoicesQuery(
            new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 0), null, null), "Paging.PageSize");
        Invalid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 20), Guid.Empty, null), "InvoiceId");
        Invalid(validator, new ListEInvoicesQuery(
            new PaginationParams(1, 20), null, "ISSUED"), "Status");
    }

    // ------------------------------------------------------------------
    // E-way bill queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetEWayBillById_Valid_And_Invalid()
    {
        var validator = new GetEWayBillByIdQueryValidator();
        Valid(validator, new GetEWayBillByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetEWayBillByIdQuery(Guid.Empty), "EWayBillId");
    }

    [Fact]
    public void ListEWayBills_Valid_And_Invalid()
    {
        var validator = new ListEWayBillsQueryValidator();
        Valid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 20), "INVOICE", Guid.NewGuid(), "ACTIVE"));

        Invalid(validator, new ListEWayBillsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 20), null, Guid.Empty, null), "DocumentId");
        Invalid(validator, new ListEWayBillsQuery(
            new PaginationParams(1, 20), null, null, "ISSUED"), "Status");
    }

    // ------------------------------------------------------------------
    // GST ledger entry queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetGstLedgerEntryById_Valid_And_Invalid()
    {
        var validator = new GetGstLedgerEntryByIdQueryValidator();
        Valid(validator, new GetGstLedgerEntryByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetGstLedgerEntryByIdQuery(Guid.Empty), "GstLedgerEntryId");
    }

    [Fact]
    public void ListGstLedgerEntries_Valid_And_Invalid()
    {
        var validator = new ListGstLedgerEntriesQueryValidator();
        Valid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), "SALE_INVOICE", "2026-11"));

        Invalid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGstLedgerEntriesQuery(
            new PaginationParams(1, 20), Guid.Empty, null, null), "DocumentId");
    }

    // ------------------------------------------------------------------
    // ITC claim queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetItcClaimById_Valid_And_Invalid()
    {
        var validator = new GetItcClaimByIdQueryValidator();
        Valid(validator, new GetItcClaimByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetItcClaimByIdQuery(Guid.Empty), "ItcClaimId");
    }

    [Fact]
    public void ListItcClaims_Valid_And_Invalid()
    {
        var validator = new ListItcClaimsQueryValidator();
        Valid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 20), null, null));
        Valid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), "REVERSED"));

        Invalid(validator, new ListItcClaimsQuery(
            new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 0), null, null), "Paging.PageSize");
        Invalid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 20), Guid.Empty, null), "SupplierInvoiceId");
        Invalid(validator, new ListItcClaimsQuery(
            new PaginationParams(1, 20), null, "PENDING"), "Status");
    }

    // ------------------------------------------------------------------
    // Reconciliation queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetReconciliationById_Valid_And_Invalid()
    {
        var validator = new GetReconciliationByIdQueryValidator();
        Valid(validator, new GetReconciliationByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReconciliationByIdQuery(Guid.Empty), "ReconciliationId");
    }

    [Fact]
    public void ListReconciliations_Valid_And_Invalid()
    {
        var validator = new ListReconciliationsQueryValidator();
        Valid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 20), "GST", "2026-11", "MATCHED"));

        Invalid(validator, new ListReconciliationsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 20), "CASH", null, null), "ReconType");
        Invalid(validator, new ListReconciliationsQuery(
            new PaginationParams(1, 20), null, null, "CLOSED"), "Status");
    }
}

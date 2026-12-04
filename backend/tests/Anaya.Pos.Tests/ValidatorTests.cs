using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.OfflineSync;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Commands.SyncConflicts;
using Anaya.Pos.Application.Queries.DaySessions;
using Anaya.Pos.Application.Queries.OfflineSync;
using Anaya.Pos.Application.Queries.Sales;
using Anaya.Pos.Application.Queries.SyncConflicts;
using Anaya.Pos.Application.Queries.Voids;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// One valid + one invalid case per validator (16 commands + 12 queries =
/// 28). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    // ------------------------------------------------------------------
    // Day-session commands.
    // ------------------------------------------------------------------

    [Fact]
    public void OpenDaySession_Valid_And_Invalid()
    {
        var validator = new OpenDaySessionCommandValidator();
        Valid(validator, new OpenDaySessionCommand(
            new OpenDaySessionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5000m)));

        Invalid(validator, new OpenDaySessionCommand(
            new OpenDaySessionRequest(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 5000m)),
            "Request.StoreId");
        Invalid(validator, new OpenDaySessionCommand(
            new OpenDaySessionRequest(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), 5000m)),
            "Request.TillId");
        Invalid(validator, new OpenDaySessionCommand(
            new OpenDaySessionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 5000m)),
            "Request.OpenedBy");
        Invalid(validator, new OpenDaySessionCommand(
            new OpenDaySessionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), -1m)),
            "Request.OpeningCash");
    }

    [Fact]
    public void CloseDaySession_Valid_And_Invalid()
    {
        var validator = new CloseDaySessionCommandValidator();
        Valid(validator, new CloseDaySessionCommand(Guid.NewGuid(), new CloseDaySessionRequest(5000m)));

        Invalid(validator, new CloseDaySessionCommand(Guid.Empty, new CloseDaySessionRequest(5000m)),
            "DaySessionId");
        Invalid(validator, new CloseDaySessionCommand(Guid.NewGuid(), new CloseDaySessionRequest(-1m)),
            "Request.ClosingCash");
    }

    // ------------------------------------------------------------------
    // Sale commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateSale_Valid_And_Invalid()
    {
        var validator = new CreateSaleCommandValidator();
        Valid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                null, false, "key-1")));

        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                null, false, "key-1")),
            "Request.InvoiceNumber");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest(new string('I', 65), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                null, false, "key-1")),
            "Request.InvoiceNumber");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1", Guid.Empty, Guid.NewGuid(), Guid.NewGuid(),
                null, false, "key-1")),
            "Request.StoreId");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1", Guid.NewGuid(), Guid.Empty, Guid.NewGuid(),
                null, false, "key-1")),
            "Request.TillId");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1", Guid.NewGuid(), Guid.NewGuid(), Guid.Empty,
                null, false, "key-1")),
            "Request.DaySessionId");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                Guid.Empty, false, "key-1")),
            "Request.CustomerId");
        Invalid(validator, new CreateSaleCommand(
            new CreateSaleRequest("INV-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                null, false, "")),
            "Request.IdempotencyKey");
    }

    [Fact]
    public void AddSaleLine_Valid_And_Invalid()
    {
        var validator = new AddSaleLineCommandValidator();
        Valid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 2m, 100m, 10m, 18m, null)));

        Invalid(validator, new AddSaleLineCommand(Guid.Empty,
            new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, 0m, null)),
            "SaleId");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.Empty, 1m, 100m, 0m, 0m, null)),
            "Request.SkuId");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 0m, 100m, 0m, 0m, null)),
            "Request.Qty");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 1m, -1m, 0m, 0m, null)),
            "Request.UnitPrice");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, -1m, 0m, null)),
            "Request.Discount");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, -1m, null)),
            "Request.TaxRate");
        Invalid(validator, new AddSaleLineCommand(Guid.NewGuid(),
            new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 0m, 0m, Guid.Empty)),
            "Request.BatchId");
    }

    [Fact]
    public void RemoveSaleLine_Valid_And_Invalid()
    {
        var validator = new RemoveSaleLineCommandValidator();
        Valid(validator, new RemoveSaleLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveSaleLineCommand(Guid.Empty, Guid.NewGuid()), "SaleId");
        Invalid(validator, new RemoveSaleLineCommand(Guid.NewGuid(), Guid.Empty), "SaleLineId");
    }

    [Fact]
    public void AddSalePayment_Valid_And_Invalid()
    {
        var validator = new AddSalePaymentCommandValidator();
        Valid(validator, new AddSalePaymentCommand(Guid.NewGuid(),
            new AddSalePaymentRequest("UPI", 100m, "ref", null)));

        Invalid(validator, new AddSalePaymentCommand(Guid.Empty,
            new AddSalePaymentRequest("CASH", 100m, null, null)),
            "SaleId");
        Invalid(validator, new AddSalePaymentCommand(Guid.NewGuid(),
            new AddSalePaymentRequest("BARTER", 100m, null, null)),
            "Request.Method");
        Invalid(validator, new AddSalePaymentCommand(Guid.NewGuid(),
            new AddSalePaymentRequest("CASH", 0m, null, null)),
            "Request.Amount");
        Invalid(validator, new AddSalePaymentCommand(Guid.NewGuid(),
            new AddSalePaymentRequest("CASH", 100m, null, "PENDING")),
            "Request.Status");
    }

    [Fact]
    public void UpdateSalePaymentStatus_Valid_And_Invalid()
    {
        var validator = new UpdateSalePaymentStatusCommandValidator();
        Valid(validator, new UpdateSalePaymentStatusCommand(Guid.NewGuid(),
            new UpdateSalePaymentStatusRequest("CAPTURED")));

        Invalid(validator, new UpdateSalePaymentStatusCommand(Guid.Empty,
            new UpdateSalePaymentStatusRequest("CAPTURED")),
            "SalePaymentId");
        Invalid(validator, new UpdateSalePaymentStatusCommand(Guid.NewGuid(),
            new UpdateSalePaymentStatusRequest("")),
            "Request.Status");
        Invalid(validator, new UpdateSalePaymentStatusCommand(Guid.NewGuid(),
            new UpdateSalePaymentStatusRequest("PENDING")),
            "Request.Status");
    }

    [Fact]
    public void CompleteSale_Valid_And_Invalid()
    {
        var validator = new CompleteSaleCommandValidator();
        Valid(validator, new CompleteSaleCommand(Guid.NewGuid()));

        Invalid(validator, new CompleteSaleCommand(Guid.Empty), "SaleId");
    }

    [Fact]
    public void VoidSale_Valid_And_Invalid()
    {
        var validator = new VoidSaleCommandValidator();
        Valid(validator, new VoidSaleCommand(Guid.NewGuid(),
            new VoidSaleRequest("CUSTOMER_LEFT", Guid.NewGuid(), Guid.NewGuid())));

        Invalid(validator, new VoidSaleCommand(Guid.Empty,
            new VoidSaleRequest("R", Guid.NewGuid(), Guid.NewGuid())),
            "SaleId");
        Invalid(validator, new VoidSaleCommand(Guid.NewGuid(),
            new VoidSaleRequest("", Guid.NewGuid(), Guid.NewGuid())),
            "Request.ReasonCode");
        Invalid(validator, new VoidSaleCommand(Guid.NewGuid(),
            new VoidSaleRequest("R", Guid.Empty, Guid.NewGuid())),
            "Request.VoidedBy");
        Invalid(validator, new VoidSaleCommand(Guid.NewGuid(),
            new VoidSaleRequest("R", Guid.NewGuid(), Guid.Empty)),
            "Request.ApprovedBy");
        var person = Guid.NewGuid();
        Invalid(validator, new VoidSaleCommand(Guid.NewGuid(),
            new VoidSaleRequest("R", person, person)),
            "Request");
    }

    [Fact]
    public void MarkSaleSynced_Valid_And_Invalid()
    {
        var validator = new MarkSaleSyncedCommandValidator();
        Valid(validator, new MarkSaleSyncedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkSaleSyncedCommand(Guid.Empty), "SaleId");
    }

    // ------------------------------------------------------------------
    // Offline-sync commands.
    // ------------------------------------------------------------------

    [Fact]
    public void EnqueueOfflineDocument_Valid_And_Invalid()
    {
        var validator = new EnqueueOfflineDocumentCommandValidator();
        Valid(validator, new EnqueueOfflineDocumentCommand(
            new EnqueueOfflineDocumentRequest("SALE", Guid.NewGuid(), "{}")));

        Invalid(validator, new EnqueueOfflineDocumentCommand(
            new EnqueueOfflineDocumentRequest("", Guid.NewGuid(), "{}")),
            "Request.DocumentType");
        Invalid(validator, new EnqueueOfflineDocumentCommand(
            new EnqueueOfflineDocumentRequest(new string('D', 101), Guid.NewGuid(), "{}")),
            "Request.DocumentType");
        Invalid(validator, new EnqueueOfflineDocumentCommand(
            new EnqueueOfflineDocumentRequest("SALE", Guid.Empty, "{}")),
            "Request.DocumentId");
        Invalid(validator, new EnqueueOfflineDocumentCommand(
            new EnqueueOfflineDocumentRequest("SALE", Guid.NewGuid(), "")),
            "Request.Payload");
    }

    [Fact]
    public void MarkOfflineSyncSynced_Valid_And_Invalid()
    {
        var validator = new MarkOfflineSyncSyncedCommandValidator();
        Valid(validator, new MarkOfflineSyncSyncedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOfflineSyncSyncedCommand(Guid.Empty), "QueueId");
    }

    [Fact]
    public void MarkOfflineSyncFailed_Valid_And_Invalid()
    {
        var validator = new MarkOfflineSyncFailedCommandValidator();
        Valid(validator, new MarkOfflineSyncFailedCommand(Guid.NewGuid(),
            new MarkOfflineSyncFailedRequest("timeout")));

        Invalid(validator, new MarkOfflineSyncFailedCommand(Guid.Empty,
            new MarkOfflineSyncFailedRequest(null)),
            "QueueId");
    }

    [Fact]
    public void MarkOfflineSyncConflict_Valid_And_Invalid()
    {
        var validator = new MarkOfflineSyncConflictCommandValidator();
        Valid(validator, new MarkOfflineSyncConflictCommand(Guid.NewGuid(),
            new MarkOfflineSyncConflictRequest(null, null)));

        Invalid(validator, new MarkOfflineSyncConflictCommand(Guid.Empty,
            new MarkOfflineSyncConflictRequest(null, null)),
            "QueueId");
    }

    [Fact]
    public void RetryOfflineSync_Valid_And_Invalid()
    {
        var validator = new RetryOfflineSyncCommandValidator();
        Valid(validator, new RetryOfflineSyncCommand(Guid.NewGuid()));

        Invalid(validator, new RetryOfflineSyncCommand(Guid.Empty), "QueueId");
    }

    // ------------------------------------------------------------------
    // Sync-conflict commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateSyncConflict_Valid_And_Invalid()
    {
        var validator = new CreateSyncConflictCommandValidator();
        Valid(validator, new CreateSyncConflictCommand(
            new CreateSyncConflictRequest("SALE", Guid.NewGuid(), null, null)));

        Invalid(validator, new CreateSyncConflictCommand(
            new CreateSyncConflictRequest("", Guid.NewGuid(), null, null)),
            "Request.DocumentType");
        Invalid(validator, new CreateSyncConflictCommand(
            new CreateSyncConflictRequest("SALE", Guid.Empty, null, null)),
            "Request.DocumentId");
    }

    [Fact]
    public void ResolveSyncConflict_Valid_And_Invalid()
    {
        var validator = new ResolveSyncConflictCommandValidator();
        Valid(validator, new ResolveSyncConflictCommand(Guid.NewGuid(),
            new ResolveSyncConflictRequest(Guid.NewGuid(), "SERVER_WINS")));

        Invalid(validator, new ResolveSyncConflictCommand(Guid.Empty,
            new ResolveSyncConflictRequest(Guid.NewGuid(), "SERVER_WINS")),
            "ConflictId");
        Invalid(validator, new ResolveSyncConflictCommand(Guid.NewGuid(),
            new ResolveSyncConflictRequest(Guid.Empty, "SERVER_WINS")),
            "Request.ResolvedBy");
        Invalid(validator, new ResolveSyncConflictCommand(Guid.NewGuid(),
            new ResolveSyncConflictRequest(Guid.NewGuid(), "")),
            "Request.Resolution");
        Invalid(validator, new ResolveSyncConflictCommand(Guid.NewGuid(),
            new ResolveSyncConflictRequest(Guid.NewGuid(), new string('R', 501))),
            "Request.Resolution");
    }

    // ------------------------------------------------------------------
    // Day-session queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetDaySessionById_Valid_And_Invalid()
    {
        var validator = new GetDaySessionByIdQueryValidator();
        Valid(validator, new GetDaySessionByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetDaySessionByIdQuery(Guid.Empty), "DaySessionId");
    }

    [Fact]
    public void ListDaySessions_Valid_And_Invalid()
    {
        var validator = new ListDaySessionsQueryValidator();
        Valid(validator, new ListDaySessionsQuery(new PaginationParams(1, 20), null, null, null));

        Invalid(validator, new ListDaySessionsQuery(new PaginationParams(0, 20), null, null, null),
            "Paging.Page");
        Invalid(validator, new ListDaySessionsQuery(new PaginationParams(1, 101), null, null, null),
            "Paging.PageSize");
        Invalid(validator, new ListDaySessionsQuery(new PaginationParams(1, 20), Guid.Empty, null, null),
            "StoreId");
        Invalid(validator, new ListDaySessionsQuery(new PaginationParams(1, 20), null, Guid.Empty, null),
            "TillId");
        Invalid(validator, new ListDaySessionsQuery(new PaginationParams(1, 20), null, null, "BOGUS"),
            "Status");
    }

    // ------------------------------------------------------------------
    // Sale queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetSaleById_Valid_And_Invalid()
    {
        var validator = new GetSaleByIdQueryValidator();
        Valid(validator, new GetSaleByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetSaleByIdQuery(Guid.Empty), "SaleId");
    }

    [Fact]
    public void ListSales_Valid_And_Invalid()
    {
        var validator = new ListSalesQueryValidator();
        Valid(validator, new ListSalesQuery(new PaginationParams(1, 20), null, null, null, null, null, null));

        Invalid(validator, new ListSalesQuery(new PaginationParams(0, 20), null, null, null, null, null, null),
            "Paging.Page");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 0), null, null, null, null, null, null),
            "Paging.PageSize");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 20), Guid.Empty, null, null, null, null, null),
            "StoreId");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 20), null, Guid.Empty, null, null, null, null),
            "TillId");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 20), null, null, Guid.Empty, null, null, null),
            "DaySessionId");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 20), null, null, null, Guid.Empty, null, null),
            "CustomerId");
        Invalid(validator, new ListSalesQuery(new PaginationParams(1, 20), null, null, null, null, "BOGUS", null),
            "Status");
    }

    [Fact]
    public void ListSaleLines_Valid_And_Invalid()
    {
        var validator = new ListSaleLinesQueryValidator();
        Valid(validator, new ListSaleLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListSaleLinesQuery(Guid.Empty, new PaginationParams(1, 20)), "SaleId");
        Invalid(validator, new ListSaleLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20)), "Paging.Page");
    }

    [Fact]
    public void ListSalePayments_Valid_And_Invalid()
    {
        var validator = new ListSalePaymentsQueryValidator();
        Valid(validator, new ListSalePaymentsQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListSalePaymentsQuery(Guid.Empty, new PaginationParams(1, 20)), "SaleId");
        Invalid(validator, new ListSalePaymentsQuery(Guid.NewGuid(), new PaginationParams(1, 101)), "Paging.PageSize");
    }

    // ------------------------------------------------------------------
    // Void queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetVoidById_Valid_And_Invalid()
    {
        var validator = new GetVoidByIdQueryValidator();
        Valid(validator, new GetVoidByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetVoidByIdQuery(Guid.Empty), "VoidId");
    }

    [Fact]
    public void ListVoids_Valid_And_Invalid()
    {
        var validator = new ListVoidsQueryValidator();
        Valid(validator, new ListVoidsQuery(new PaginationParams(1, 20), null));

        Invalid(validator, new ListVoidsQuery(new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListVoidsQuery(new PaginationParams(1, 20), Guid.Empty), "SaleId");
    }

    // ------------------------------------------------------------------
    // Offline-sync queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetOfflineSyncQueueEntryById_Valid_And_Invalid()
    {
        var validator = new GetOfflineSyncQueueEntryByIdQueryValidator();
        Valid(validator, new GetOfflineSyncQueueEntryByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetOfflineSyncQueueEntryByIdQuery(Guid.Empty), "QueueId");
    }

    [Fact]
    public void ListOfflineSyncQueue_Valid_And_Invalid()
    {
        var validator = new ListOfflineSyncQueueQueryValidator();
        Valid(validator, new ListOfflineSyncQueueQuery(new PaginationParams(1, 20), null, null, null));

        Invalid(validator, new ListOfflineSyncQueueQuery(new PaginationParams(0, 20), null, null, null),
            "Paging.Page");
        Invalid(validator, new ListOfflineSyncQueueQuery(new PaginationParams(1, 20), "BOGUS", null, null),
            "Status");
        Invalid(validator, new ListOfflineSyncQueueQuery(new PaginationParams(1, 20), null, null, Guid.Empty),
            "DocumentId");
    }

    // ------------------------------------------------------------------
    // Sync-conflict queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetSyncConflictById_Valid_And_Invalid()
    {
        var validator = new GetSyncConflictByIdQueryValidator();
        Valid(validator, new GetSyncConflictByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetSyncConflictByIdQuery(Guid.Empty), "ConflictId");
    }

    [Fact]
    public void ListSyncConflicts_Valid_And_Invalid()
    {
        var validator = new ListSyncConflictsQueryValidator();
        Valid(validator, new ListSyncConflictsQuery(new PaginationParams(1, 20), null, null, null));

        Invalid(validator, new ListSyncConflictsQuery(new PaginationParams(1, 20), "BOGUS", null, null),
            "Status");
        Invalid(validator, new ListSyncConflictsQuery(new PaginationParams(1, 20), null, null, Guid.Empty),
            "DocumentId");
    }
}

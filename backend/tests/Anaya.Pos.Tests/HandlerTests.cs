using System.Linq.Expressions;
using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.OfflineSync;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Application.Commands.SyncConflicts;
using Anaya.Pos.Application.Consumers;
using Anaya.Pos.Application.Queries.DaySessions;
using Anaya.Pos.Application.Queries.OfflineSync;
using Anaya.Pos.Application.Queries.Sales;
using Anaya.Pos.Application.Queries.SyncConflicts;
using Anaya.Pos.Application.Queries.Voids;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Handler tests for the POS service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the till-day open/close rules and expected-cash computation, sale
/// creation against an OPEN session only, line/payment rules, completion
/// coverage, void approval, idempotency replays, offline-sync lifecycles,
/// conflict resolution, and that every outbox write forwards the entity's
/// real id (the Catalog v1 Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Pos.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets; POS owns the till day and the
/// invoice, never stock quantities — the stock movement is Inventory's job,
/// driven by PosSaleCompleted / PosSaleVoided):
///   Commands (16): OpenDaySession, CloseDaySession; CreateSale,
///     AddSaleLine, RemoveSaleLine, AddSalePayment, UpdateSalePaymentStatus,
///     CompleteSale, VoidSale, MarkSaleSynced; EnqueueOfflineDocument,
///     MarkOfflineSyncSynced, MarkOfflineSyncFailed, MarkOfflineSyncConflict,
///     RetryOfflineSync; CreateSyncConflict, ResolveSyncConflict.
///   Queries (12): GetDaySessionById, ListDaySessions; GetSaleById,
///     ListSales, ListSaleLines, ListSalePayments; GetVoidById, ListVoids;
///     GetOfflineSyncQueueEntryById, ListOfflineSyncQueue;
///     GetSyncConflictById, ListSyncConflicts.
///   Consumers (1): ReturnReceived (built 2026-12-19, S-E1.8) marks the
///     original sale RETURNED and accumulates returned qty per line;
///     ORDER-source returns ack as a no-op, over-returns fail (nack).
///   Outbox events (6, Shared.Contracts): PosDaySessionOpened (aggregate
///     "DaySession"), PosDaySessionClosed (aggregate "DaySession"),
///     PosSaleCompleted (aggregate "Sale"), PosSaleVoided (aggregate
///     "Sale"), PosOfflineSyncCompleted (aggregate "OfflineSyncQueue"),
///     PosSyncConflictRaised (aggregate "SyncConflict"). DRAFT creation of
///     a sale emits nothing; updates, deletes and cancellations emit
///     nothing either.
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The one place that bites
///     is MarkOfflineSyncConflict: it marks the entry CONFLICT before
///     creating the SyncConflict row, so a failure after the mark would
///     leave the entry conflicted in memory (in production the whole
///     SaveChanges rolls back). A test must NOT assert entry state after a
///     failed mark-conflict — it asserts the failure result instead.
///   A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved, and AddSaleLine relies on that —
///     it adds the line, lists the sale's lines, then adds the new line to
///     the list before recalculating. A naive fake (Add immediately
///     visible) would double-count the new line. The fake therefore stages
///     added entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid OpenedBy = Guid.NewGuid();
    private static readonly Guid VoidedBy = Guid.NewGuid();
    private static readonly Guid ApprovedBy = Guid.NewGuid();

    // Slice 3 actors: JWT-derived in production, explicit here. Actor is the
    // cashier/manager acting; ApproverActor is the step-up manager.
    private static readonly PosActor Actor = PosActor.Unrestricted(OpenedBy,
        "pos.sell", "pos.day.open", "pos.day.close", "pos.void", "pos.sync.resolve");
    private static readonly PosActor VoidActor = PosActor.Unrestricted(VoidedBy, "pos.void");
    private static readonly PosActor ApproverActor = PosActor.Unrestricted(ApprovedBy,
        "pos.void.approve", "pos.day.close.override", "pos.day.reopen");

    // ------------------------------------------------------------------
    // Day sessions.
    // ------------------------------------------------------------------

    [Fact]
    public async Task OpenDaySession_Succeeds_EmitsPosDaySessionOpened_WithRealId()
    {
        var world = new World();

        var result = await world.OpenDaySessionHandler().Handle(
            new OpenDaySessionCommand(new OpenDaySessionRequest(StoreId, TillId, 5000m), Actor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(DaySession.Open);
        result.Value.OpeningCash.Should().Be(5000m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("DaySession");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(PosDaySessionOpened));
        var evt = (PosDaySessionOpened)payload;
        evt.DaySessionId.Should().Be(result.Value.Id);
        evt.StoreId.Should().Be(StoreId);
        evt.TillId.Should().Be(TillId);
        evt.OpeningCash.Should().Be(5000m);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task OpenDaySession_SecondOpenForSameTill_ReturnsConflict()
    {
        var world = new World();
        world.SeedSession();

        var duplicate = await world.OpenDaySessionHandler().Handle(
            new OpenDaySessionCommand(new OpenDaySessionRequest(StoreId, TillId, 5000m), Actor),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task OpenDaySession_DifferentTill_Succeeds()
    {
        var world = new World();
        world.SeedSession();

        var result = await world.OpenDaySessionHandler().Handle(
            new OpenDaySessionCommand(new OpenDaySessionRequest(StoreId, Guid.NewGuid(), 1000m), Actor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task OpenDaySession_AfterClose_WithoutApprover_Conflict_WithApprover_Succeeds()
    {
        var world = new World();
        var session = world.SeedSession();
        var closed = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();

        var blocked = await world.OpenDaySessionHandler().Handle(
            new OpenDaySessionCommand(new OpenDaySessionRequest(StoreId, TillId, 5000m), Actor),
            CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("conflict");

        var reopened = await world.OpenDaySessionHandler().Handle(
            new OpenDaySessionCommand(
                new OpenDaySessionRequest(StoreId, TillId, 5000m, "Till closed by mistake"),
                Actor, ApproverActor),
            CancellationToken.None);

        reopened.IsSuccess.Should().BeTrue();
        reopened.Value!.ReopenOfSessionId.Should().Be(session.Id);
        reopened.Value.ReopenApprovedBy.Should().Be(ApprovedBy);
    }

    [Fact]
    public async Task CloseDaySession_NoSales_ExpectedEqualsOpeningCash()
    {
        var world = new World();
        var session = world.SeedSession(openingCash: 5000m);

        var result = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(DaySession.Closed);
        result.Value.ExpectedCash.Should().Be(5000m);
        result.Value.Variance.Should().Be(0m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("DaySession");
        aggregateId.Should().Be(session.Id);
        eventType.Should().Be(nameof(PosDaySessionClosed));
        var evt = (PosDaySessionClosed)payload;
        evt.ClosingCash.Should().Be(5000m);
        evt.ExpectedCash.Should().Be(5000m);
        evt.Variance.Should().Be(0m);
    }

    [Fact]
    public async Task CloseDaySession_ExpectedCash_CountsCashCappedAtTotal_ExcludesOthers()
    {
        var world = new World();
        var session = world.SeedSession(openingCash: 5000m);

        // Cash 400 on a 330 sale: capped at 330 (overpayment is change).
        await world.SeedCompletedSaleAsync(session.Id, "INV-1", 330m, ("CASH", 400m, "AUTHORISED"));
        // UPI 100 on a 100 sale: not cash, not counted.
        await world.SeedCompletedSaleAsync(session.Id, "INV-2", 100m, ("UPI", 100m, "CAPTURED"));
        // Cash 200 captured on a 200 sale: counted.
        await world.SeedCompletedSaleAsync(session.Id, "INV-3", 200m, ("CASH", 200m, "CAPTURED"));
        // Cash 150 on a 150 sale, then voided: excluded.
        var voided = await world.SeedCompletedSaleAsync(session.Id, "INV-4", 150m, ("CASH", 150m, "AUTHORISED"));
        var voidResult = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(voided, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);
        voidResult.IsSuccess.Should().BeTrue();
        // DRAFT sale with cash: not completed, excluded.
        world.SeedDraftSaleWithPayment(session.Id, "INV-5", 50m, ("CASH", 50m, "AUTHORISED"));
        // Cash FAILED 100 on a completed 100 sale: never counted.
        var failedSaleId = await world.SeedCompletedSaleAsync(session.Id, "INV-6", 100m, ("CASH", 100m, "AUTHORISED"));
        world.SeedPayment(failedSaleId, "CASH", 100m, "FAILED");
        // Cash REFUNDED 100 on a 100 sale: given back, not counted.
        var refunded = await world.SeedCompletedSaleAsync(session.Id, "INV-7", 100m, ("CASH", 100m, "AUTHORISED"));
        var paymentId = world.Payments.Items.Single(p => p.SaleId == refunded).Id;
        var refundedResult = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(paymentId, new UpdateSalePaymentStatusRequest("CAPTURED")),
            CancellationToken.None);
        refundedResult.IsSuccess.Should().BeTrue();
        var refundResult = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(paymentId, new UpdateSalePaymentStatusRequest("REFUNDED")),
            CancellationToken.None);
        refundResult.IsSuccess.Should().BeTrue();

        // Expected: 5000 + 330 (capped) + 200 = 5530.
        var result = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5500m, "Draft INV-5 left open at close"), Actor, ApproverActor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ExpectedCash.Should().Be(5530m);
        result.Value.Variance.Should().Be(-30m);
    }

    [Fact]
    public async Task CloseDaySession_AlreadyClosed_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var closed = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();

        var again = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CloseDaySession_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(Guid.NewGuid(), new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Sales — create.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateSale_Succeeds_Draft_NoOutbox()
    {
        var world = new World();
        var session = world.SeedSession();

        var result = await world.CreateSaleHandler().Handle(
            new CreateSaleCommand(new CreateSaleRequest("INV-1001", StoreId, TillId, session.Id,
                null, false, "key-1"), Actor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Sale.Draft);
        result.Value.InvoiceNumber.Should().Be("INV-1001");
        result.Value.GrandTotal.Should().Be(0m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSale_ClosedSession_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var closed = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(session.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();

        var result = await world.CreateSaleHandler().Handle(
            new CreateSaleCommand(new CreateSaleRequest("INV-1001", StoreId, TillId, session.Id,
                null, false, "key-1"), Actor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateSale_UnknownSession_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateSaleHandler().Handle(
            new CreateSaleCommand(new CreateSaleRequest("INV-1001", StoreId, TillId, Guid.NewGuid(),
                null, false, "key-1"), Actor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateSale_DuplicateInvoice_ReturnsConflict()
    {
        var world = new World();
        var session = world.SeedSession();
        world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.CreateSaleHandler().Handle(
            new CreateSaleCommand(new CreateSaleRequest("INV-1001", StoreId, TillId, session.Id,
                null, false, "key-2"), Actor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task CreateSale_RepeatedIdempotencyKey_ReturnsOriginal()
    {
        var world = new World();
        var session = world.SeedSession();
        var original = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var replay = await world.CreateSaleHandler().Handle(
            new CreateSaleCommand(new CreateSaleRequest("INV-1002", StoreId, TillId, session.Id,
                null, false, "key-1"), Actor),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(original.Id);
        replay.Value.InvoiceNumber.Should().Be("INV-1001");
        world.Sales.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Sales — lines.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddSaleLine_Succeeds_RecalculatesTotals_Once()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(sale.Id, new AddSaleLineRequest(Guid.NewGuid(), 2m, 100m, 10m, 18m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TaxAmount.Should().Be(34.20m);
        result.Value.LineTotal.Should().Be(224.20m);
        // The new line is counted exactly once (the EF staging behaviour):
        // subtotal 200, discount 10, tax 34.20, grand total 224.20.
        var stored = world.Sales.Items.Single(s => s.Id == sale.Id);
        stored.Subtotal.Should().Be(200m);
        stored.DiscountTotal.Should().Be(10m);
        stored.TaxTotal.Should().Be(34.20m);
        stored.GrandTotal.Should().Be(224.20m);
    }

    [Fact]
    public async Task AddSaleLine_SecondLine_AccumulatesTotals()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        var first = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(sale.Id, new AddSaleLineRequest(Guid.NewGuid(), 2m, 100m, 10m, 18m, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(sale.Id, new AddSaleLineRequest(Guid.NewGuid(), 1m, 66m, 0m, 0m, null)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        var stored = world.Sales.Items.Single(s => s.Id == sale.Id);
        stored.Subtotal.Should().Be(266m);
        stored.GrandTotal.Should().Be(290.20m);
    }

    [Fact]
    public async Task AddSaleLine_CompletedSale_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));

        var result = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(saleId, new AddSaleLineRequest(Guid.NewGuid(), 1m, 10m, 0m, 0m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddSaleLine_UnknownSale_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(Guid.NewGuid(), new AddSaleLineRequest(Guid.NewGuid(), 1m, 10m, 0m, 0m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddSaleLine_DiscountAboveValue_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.AddSaleLineHandler().Handle(
            new AddSaleLineCommand(sale.Id, new AddSaleLineRequest(Guid.NewGuid(), 1m, 100m, 101m, 18m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveSaleLine_Succeeds_RecalculatesTotals()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        var line = world.SeedSaleLine(sale.Id, 2m, 100m, 10m, 18m);
        world.SeedSaleLine(sale.Id, 1m, 66m, 0m, 0m);
        world.RecalculateSale(sale.Id);

        var result = await world.RemoveSaleLineHandler().Handle(
            new RemoveSaleLineCommand(sale.Id, line.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var stored = world.Sales.Items.Single(s => s.Id == sale.Id);
        stored.Subtotal.Should().Be(66m);
        stored.GrandTotal.Should().Be(66m);
        world.Lines.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveSaleLine_UnknownLine_ReturnsNotFound()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.RemoveSaleLineHandler().Handle(
            new RemoveSaleLineCommand(sale.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveSaleLine_LineOfAnotherSale_ReturnsNotFound()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale1 = world.SeedDraftSale(session.Id, "INV-1", "key-1");
        var sale2 = world.SeedDraftSale(session.Id, "INV-2", "key-2");
        var line = world.SeedSaleLine(sale1.Id, 1m, 100m, 0m, 0m);

        var result = await world.RemoveSaleLineHandler().Handle(
            new RemoveSaleLineCommand(sale2.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveSaleLine_CompletedSale_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));
        var lineId = world.Lines.Items.Single(l => l.SaleId == saleId).Id;

        var result = await world.RemoveSaleLineHandler().Handle(
            new RemoveSaleLineCommand(saleId, lineId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Sales — payments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddSalePayment_Succeeds_DefaultsAuthorised()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.AddSalePaymentHandler().Handle(
            new AddSalePaymentCommand(sale.Id, new AddSalePaymentRequest("CASH", 330m, null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SalePayment.Authorised);
        result.Value.Method.Should().Be("CASH");
    }

    [Fact]
    public async Task AddSalePayment_CompletedSale_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));

        var result = await world.AddSalePaymentHandler().Handle(
            new AddSalePaymentCommand(saleId, new AddSalePaymentRequest("UPI", 10m, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddSalePayment_UnknownSale_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AddSalePaymentHandler().Handle(
            new AddSalePaymentCommand(Guid.NewGuid(), new AddSalePaymentRequest("CASH", 10m, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddSalePayment_UnknownMethod_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.AddSalePaymentHandler().Handle(
            new AddSalePaymentCommand(sale.Id, new AddSalePaymentRequest("BARTER", 10m, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateSalePaymentStatus_CapturedThenRefunded_Succeeds()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        var payment = world.SeedPayment(sale.Id, "CARD", 100m, "AUTHORISED");

        var captured = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(payment.Id, new UpdateSalePaymentStatusRequest("CAPTURED")),
            CancellationToken.None);
        captured.IsSuccess.Should().BeTrue();
        captured.Value!.Status.Should().Be("CAPTURED");

        var refunded = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(payment.Id, new UpdateSalePaymentStatusRequest("REFUNDED")),
            CancellationToken.None);
        refunded.IsSuccess.Should().BeTrue();
        refunded.Value!.Status.Should().Be("REFUNDED");
    }

    [Fact]
    public async Task UpdateSalePaymentStatus_BadTransition_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        var payment = world.SeedPayment(sale.Id, "CARD", 100m, "AUTHORISED");

        var result = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(payment.Id, new UpdateSalePaymentStatusRequest("REFUNDED")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateSalePaymentStatus_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateSalePaymentStatusHandler().Handle(
            new UpdateSalePaymentStatusCommand(Guid.NewGuid(), new UpdateSalePaymentStatusRequest("CAPTURED")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Sales — complete.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CompleteSale_Succeeds_EmitsPosSaleCompleted_WithLines()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        var sku = Guid.NewGuid();
        world.SeedSaleLine(sale.Id, 2m, 100m, 10m, 18m, sku);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CASH", 224.20m, "AUTHORISED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Sale.Completed);
        result.Value.GrandTotal.Should().Be(224.20m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Sale");
        aggregateId.Should().Be(sale.Id);
        eventType.Should().Be(nameof(PosSaleCompleted));
        var evt = (PosSaleCompleted)payload;
        evt.SaleId.Should().Be(sale.Id);
        evt.InvoiceNumber.Should().Be("INV-1001");
        evt.GrandTotal.Should().Be(224.20m);
        evt.Lines.Should().ContainSingle();
        evt.Lines[0].SkuId.Should().Be(sku);
        evt.Lines[0].Qty.Should().Be(2m);
    }

    [Fact]
    public async Task CompleteSale_NoLines_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteSale_Underpaid_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CASH", 50m, "AUTHORISED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteSale_FailedPayment_DoesNotCoverTotal()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CARD", 100m, "FAILED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteSale_RefundedPayment_DoesNotCoverTotal()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CARD", 100m, "REFUNDED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteSale_SplitPaymentsCoverTotal_Succeeds()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CASH", 60m, "AUTHORISED");
        world.SeedPayment(sale.Id, "UPI", 40m, "CAPTURED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CompleteSale_Overpayment_Allowed()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CASH", 500m, "AUTHORISED");

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CompleteSale_AlreadyCompleted_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(saleId, Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteSale_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(Guid.NewGuid(), Actor), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Sales — void.
    // ------------------------------------------------------------------

    [Fact]
    public async Task VoidSale_Succeeds_CreatesVoidRecord_EmitsPosSaleVoided()
    {
        var world = new World();
        var session = world.SeedSession();
        var sku = Guid.NewGuid();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 330m, ("CASH", 330m, "AUTHORISED"), sku);

        var result = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(saleId, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SaleId.Should().Be(saleId);
        result.Value.ReasonCode.Should().Be("CUSTOMER_LEFT");
        result.Value.VoidedBy.Should().Be(VoidedBy);
        result.Value.ApprovedBy.Should().Be(ApprovedBy);
        world.Sales.Items.Single(s => s.Id == saleId).Status.Should().Be(Sale.Voided);
        world.Voids.Items.Should().ContainSingle();
        var outbox = world.Outbox.Written.Where(w => w.EventType == nameof(PosSaleVoided)).ToList();
        outbox.Should().ContainSingle();
        outbox[0].AggregateId.Should().Be(saleId);
        var evt = (PosSaleVoided)outbox[0].Payload;
        evt.GrandTotal.Should().Be(330m);
        evt.Lines.Should().ContainSingle();
        evt.Lines[0].SkuId.Should().Be(sku);
    }

    [Fact]
    public async Task VoidSale_DraftSale_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var result = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(sale.Id, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Voids.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task VoidSale_AlreadyVoided_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));
        var first = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(saleId, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(saleId, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        world.Voids.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task VoidSale_SelfApproval_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));

        var result = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(saleId, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, VoidActor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Voids.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task VoidSale_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(Guid.NewGuid(), new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Sales — mark synced.
    // ------------------------------------------------------------------

    [Fact]
    public async Task MarkSaleSynced_OfflineSale_Succeeds()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1", offlineCreated: true);

        var result = await world.MarkSaleSyncedHandler().Handle(
            new MarkSaleSyncedCommand(sale.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SyncedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task MarkSaleSynced_OnlineSale_ReturnsValidation()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1", offlineCreated: false);

        var result = await world.MarkSaleSyncedHandler().Handle(
            new MarkSaleSyncedCommand(sale.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkSaleSynced_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkSaleSyncedHandler().Handle(
            new MarkSaleSyncedCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Offline sync queue.
    // ------------------------------------------------------------------

    [Fact]
    public async Task EnqueueOfflineDocument_Succeeds_StartsQueued()
    {
        var world = new World();
        var documentId = Guid.NewGuid();

        var result = await world.EnqueueOfflineDocumentHandler().Handle(
            new EnqueueOfflineDocumentCommand(new EnqueueOfflineDocumentRequest("SALE", documentId, "{\"total\":330}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Queued);
        result.Value.DocumentType.Should().Be("SALE");
        result.Value.DocumentId.Should().Be(documentId);
        result.Value.Attempts.Should().Be(0);
    }

    [Fact]
    public async Task EnqueueOfflineDocument_DuplicateQueued_ReturnsConflict()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        world.SeedQueueEntry("SALE", documentId);

        var result = await world.EnqueueOfflineDocumentHandler().Handle(
            new EnqueueOfflineDocumentCommand(new EnqueueOfflineDocumentRequest("SALE", documentId, "{}")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task EnqueueOfflineDocument_AfterSynced_AllowsNewEntry()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        var entry = world.SeedQueueEntry("SALE", documentId);
        var synced = await world.MarkOfflineSyncSyncedHandler().Handle(
            new MarkOfflineSyncSyncedCommand(entry.Id), CancellationToken.None);
        synced.IsSuccess.Should().BeTrue();

        var result = await world.EnqueueOfflineDocumentHandler().Handle(
            new EnqueueOfflineDocumentCommand(new EnqueueOfflineDocumentRequest("SALE", documentId, "{}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task MarkOfflineSyncSynced_Succeeds_EmitsPosOfflineSyncCompleted()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        var entry = world.SeedQueueEntry("SALE", documentId);

        var result = await world.MarkOfflineSyncSyncedHandler().Handle(
            new MarkOfflineSyncSyncedCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Synced);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("OfflineSyncQueue");
        aggregateId.Should().Be(entry.Id);
        eventType.Should().Be(nameof(PosOfflineSyncCompleted));
        var evt = (PosOfflineSyncCompleted)payload;
        evt.QueueId.Should().Be(entry.Id);
        evt.DocumentType.Should().Be("SALE");
        evt.DocumentId.Should().Be(documentId);
    }

    [Fact]
    public async Task MarkOfflineSyncSynced_NonQueued_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var synced = await world.MarkOfflineSyncSyncedHandler().Handle(
            new MarkOfflineSyncSyncedCommand(entry.Id), CancellationToken.None);
        synced.IsSuccess.Should().BeTrue();

        var again = await world.MarkOfflineSyncSyncedHandler().Handle(
            new MarkOfflineSyncSyncedCommand(entry.Id), CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOfflineSyncSynced_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkOfflineSyncSyncedHandler().Handle(
            new MarkOfflineSyncSyncedCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkOfflineSyncFailed_Succeeds_CountsAttempt()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());

        var result = await world.MarkOfflineSyncFailedHandler().Handle(
            new MarkOfflineSyncFailedCommand(entry.Id, new MarkOfflineSyncFailedRequest("timeout")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Failed);
        result.Value.Attempts.Should().Be(1);
        result.Value.LastError.Should().Be("timeout");
    }

    [Fact]
    public async Task MarkOfflineSyncFailed_NonQueued_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var failed = await world.MarkOfflineSyncFailedHandler().Handle(
            new MarkOfflineSyncFailedCommand(entry.Id, new MarkOfflineSyncFailedRequest("x")),
            CancellationToken.None);
        failed.IsSuccess.Should().BeTrue();

        var again = await world.MarkOfflineSyncFailedHandler().Handle(
            new MarkOfflineSyncFailedCommand(entry.Id, new MarkOfflineSyncFailedRequest("y")),
            CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOfflineSyncConflict_Succeeds_OpensConflict_EmitsPosSyncConflictRaised()
    {
        var world = new World();
        var documentId = Guid.NewGuid();
        var entry = world.SeedQueueEntry("SALE", documentId);

        var result = await world.MarkOfflineSyncConflictHandler().Handle(
            new MarkOfflineSyncConflictCommand(entry.Id,
                new MarkOfflineSyncConflictRequest("{\"total\":330}", "{\"total\":300}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Conflict);
        world.Conflicts.Items.Should().ContainSingle();
        var conflict = world.Conflicts.Items[0];
        conflict.DocumentType.Should().Be("SALE");
        conflict.DocumentId.Should().Be(documentId);
        conflict.Status.Should().Be(SyncConflict.Open);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("SyncConflict");
        aggregateId.Should().Be(conflict.Id);
        eventType.Should().Be(nameof(PosSyncConflictRaised));
        var evt = (PosSyncConflictRaised)payload;
        evt.ConflictId.Should().Be(conflict.Id);
        evt.DocumentId.Should().Be(documentId);
    }

    [Fact]
    public async Task MarkOfflineSyncConflict_NonQueued_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var failed = await world.MarkOfflineSyncFailedHandler().Handle(
            new MarkOfflineSyncFailedCommand(entry.Id, new MarkOfflineSyncFailedRequest("x")),
            CancellationToken.None);
        failed.IsSuccess.Should().BeTrue();

        var result = await world.MarkOfflineSyncConflictHandler().Handle(
            new MarkOfflineSyncConflictCommand(entry.Id,
                new MarkOfflineSyncConflictRequest(null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Conflicts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RetryOfflineSync_Failed_ReturnsToQueued()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var failed = await world.MarkOfflineSyncFailedHandler().Handle(
            new MarkOfflineSyncFailedCommand(entry.Id, new MarkOfflineSyncFailedRequest("x")),
            CancellationToken.None);
        failed.IsSuccess.Should().BeTrue();

        var result = await world.RetryOfflineSyncHandler().Handle(
            new RetryOfflineSyncCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Queued);
    }

    [Fact]
    public async Task RetryOfflineSync_ConflictWithOpenConflict_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var conflicted = await world.MarkOfflineSyncConflictHandler().Handle(
            new MarkOfflineSyncConflictCommand(entry.Id,
                new MarkOfflineSyncConflictRequest(null, null)),
            CancellationToken.None);
        conflicted.IsSuccess.Should().BeTrue();

        var result = await world.RetryOfflineSyncHandler().Handle(
            new RetryOfflineSyncCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RetryOfflineSync_ConflictAfterResolution_Succeeds()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        var conflicted = await world.MarkOfflineSyncConflictHandler().Handle(
            new MarkOfflineSyncConflictCommand(entry.Id,
                new MarkOfflineSyncConflictRequest(null, null)),
            CancellationToken.None);
        conflicted.IsSuccess.Should().BeTrue();
        var conflict = world.Conflicts.Items[0];
        var resolved = await world.ResolveSyncConflictHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("SERVER_WINS"), Actor),
            CancellationToken.None);
        resolved.IsSuccess.Should().BeTrue();

        var result = await world.RetryOfflineSyncHandler().Handle(
            new RetryOfflineSyncCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(OfflineSyncQueue.Queued);
    }

    [Fact]
    public async Task RetryOfflineSync_Queued_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());

        var result = await world.RetryOfflineSyncHandler().Handle(
            new RetryOfflineSyncCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RetryOfflineSync_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RetryOfflineSyncHandler().Handle(
            new RetryOfflineSyncCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Sync conflicts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateSyncConflict_Succeeds_EmitsPosSyncConflictRaised()
    {
        var world = new World();
        var documentId = Guid.NewGuid();

        var result = await world.CreateSyncConflictHandler().Handle(
            new CreateSyncConflictCommand(new CreateSyncConflictRequest("SALE", documentId, "{\"total\":330}", "{\"total\":300}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SyncConflict.Open);
        result.Value.DocumentId.Should().Be(documentId);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("SyncConflict");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(PosSyncConflictRaised));
    }

    [Fact]
    public async Task ResolveSyncConflict_Succeeds()
    {
        var world = new World();
        var conflict = world.SeedConflict("SALE", Guid.NewGuid());
        // ResolvedBy is the JWT actor now (Slice 3), not a body GUID.

        var result = await world.ResolveSyncConflictHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("SERVER_WINS"), Actor),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SyncConflict.Resolved);
        result.Value.ResolvedBy.Should().Be(Actor.UserId);
        result.Value.Resolution.Should().Be("SERVER_WINS");
    }

    [Fact]
    public async Task ResolveSyncConflict_AlreadyResolved_ReturnsValidation()
    {
        var world = new World();
        var conflict = world.SeedConflict("SALE", Guid.NewGuid());
        var resolved = await world.ResolveSyncConflictHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("SERVER_WINS"), Actor),
            CancellationToken.None);
        resolved.IsSuccess.Should().BeTrue();

        var again = await world.ResolveSyncConflictHandler().Handle(
            new ResolveSyncConflictCommand(conflict.Id,
                new ResolveSyncConflictRequest("LOCAL_WINS"), Actor),
            CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ResolveSyncConflict_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ResolveSyncConflictHandler().Handle(
            new ResolveSyncConflictCommand(Guid.NewGuid(),
                new ResolveSyncConflictRequest("SERVER_WINS"), Actor),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetDaySessionById_Found_And_NotFound()
    {
        var world = new World();
        var session = world.SeedSession();

        var found = await world.GetDaySessionByIdHandler().Handle(
            new GetDaySessionByIdQuery(session.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(session.Id);

        var missing = await world.GetDaySessionByIdHandler().Handle(
            new GetDaySessionByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListDaySessions_FiltersByStoreAndStatus()
    {
        var world = new World();
        var open = world.SeedSession();
        var closed = world.SeedSession();
        var closedResult = await world.CloseDaySessionHandler().Handle(
            new CloseDaySessionCommand(closed.Id, new CloseDaySessionRequest(5000m), Actor),
            CancellationToken.None);
        closedResult.IsSuccess.Should().BeTrue();
        world.SeedSession(storeId: Guid.NewGuid());

        var byStore = await world.ListDaySessionsHandler().Handle(
            new ListDaySessionsQuery(new PaginationParams(1, 20), StoreId, null, null),
            CancellationToken.None);
        byStore.IsSuccess.Should().BeTrue();
        byStore.Value!.Total.Should().Be(2);

        var byStatus = await world.ListDaySessionsHandler().Handle(
            new ListDaySessionsQuery(new PaginationParams(1, 20), null, null, DaySession.Closed),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(closed.Id);
    }

    [Fact]
    public async Task GetSaleById_Found_And_NotFound()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");

        var found = await world.GetSaleByIdHandler().Handle(
            new GetSaleByIdQuery(sale.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.InvoiceNumber.Should().Be("INV-1001");

        var missing = await world.GetSaleByIdHandler().Handle(
            new GetSaleByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSales_FiltersByStoreStatusAndOffline()
    {
        var world = new World();
        var session = world.SeedSession();
        world.SeedDraftSale(session.Id, "INV-1", "key-1");
        var completedId = await world.SeedCompletedSaleAsync(session.Id, "INV-2", 100m, ("CASH", 100m, "AUTHORISED"));
        world.SeedDraftSale(session.Id, "INV-3", "key-3", offlineCreated: true);

        var byStatus = await world.ListSalesHandler().Handle(
            new ListSalesQuery(new PaginationParams(1, 20), null, null, null, null, Sale.Completed, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(completedId);

        var offline = await world.ListSalesHandler().Handle(
            new ListSalesQuery(new PaginationParams(1, 20), null, null, null, null, null, true),
            CancellationToken.None);
        offline.Value!.Total.Should().Be(1);
        offline.Value.Items[0].InvoiceNumber.Should().Be("INV-3");
    }

    [Fact]
    public async Task ListSaleLines_ListsLines_And_UnknownSale_NotFound()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedSaleLine(sale.Id, 1m, 100m, 0m, 0m);
        world.SeedSaleLine(sale.Id, 2m, 50m, 0m, 0m);

        var listed = await world.ListSaleLinesHandler().Handle(
            new ListSaleLinesQuery(sale.Id, new PaginationParams(1, 20)), CancellationToken.None);
        listed.IsSuccess.Should().BeTrue();
        listed.Value!.Total.Should().Be(2);

        var missing = await world.ListSaleLinesHandler().Handle(
            new ListSaleLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSalePayments_ListsPayments_And_UnknownSale_NotFound()
    {
        var world = new World();
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-1001", "key-1");
        world.SeedPayment(sale.Id, "CASH", 60m, "AUTHORISED");
        world.SeedPayment(sale.Id, "UPI", 40m, "CAPTURED");

        var listed = await world.ListSalePaymentsHandler().Handle(
            new ListSalePaymentsQuery(sale.Id, new PaginationParams(1, 20)), CancellationToken.None);
        listed.IsSuccess.Should().BeTrue();
        listed.Value!.Total.Should().Be(2);

        var missing = await world.ListSalePaymentsHandler().Handle(
            new ListSalePaymentsQuery(Guid.NewGuid(), new PaginationParams(1, 20)), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetVoidById_Found_And_ListVoids_BySale()
    {
        var world = new World();
        var session = world.SeedSession();
        var saleId = await world.SeedCompletedSaleAsync(session.Id, "INV-1", 100m, ("CASH", 100m, "AUTHORISED"));
        var voided = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(saleId, new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);
        voided.IsSuccess.Should().BeTrue();

        var found = await world.GetVoidByIdHandler().Handle(
            new GetVoidByIdQuery(voided.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.SaleId.Should().Be(saleId);

        var missing = await world.GetVoidByIdHandler().Handle(
            new GetVoidByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();

        var listed = await world.ListVoidsHandler().Handle(
            new ListVoidsQuery(new PaginationParams(1, 20), saleId), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetOfflineSyncQueueEntryById_Found_And_ListFiltersByStatus()
    {
        var world = new World();
        var entry = world.SeedQueueEntry("SALE", Guid.NewGuid());
        world.SeedQueueEntry("REFUND", Guid.NewGuid());

        var found = await world.GetOfflineSyncQueueEntryByIdHandler().Handle(
            new GetOfflineSyncQueueEntryByIdQuery(entry.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();

        var listed = await world.ListOfflineSyncQueueHandler().Handle(
            new ListOfflineSyncQueueQuery(new PaginationParams(1, 20), OfflineSyncQueue.Queued, null, null),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetSyncConflictById_Found_And_ListFiltersByStatus()
    {
        var world = new World();
        var conflict = world.SeedConflict("SALE", Guid.NewGuid());
        world.SeedConflict("REFUND", Guid.NewGuid());

        var found = await world.GetSyncConflictByIdHandler().Handle(
            new GetSyncConflictByIdQuery(conflict.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();

        var listed = await world.ListSyncConflictsHandler().Handle(
            new ListSyncConflictsQuery(new PaginationParams(1, 20), SyncConflict.Open, null, null),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(2);
    }


    // ------------------------------------------------------------------
    // ReturnReceived consumer (S-E1.8): sale RETURNED + per-line qty.
    // ------------------------------------------------------------------

    private static ReturnReceived ReturnEvent(Guid saleId, string sourceType,
        params (Guid SkuId, decimal Qty)[] lines) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "RET-1", sourceType, saleId, StoreId,
            lines.Select(l => new ReturnLineItem(l.SkuId, l.Qty, 0m, 0m, "GOOD")).ToList(),
            DateTimeOffset.UtcNow);

    /// <summary>A COMPLETED sale with the given (SKU, qty) lines at ₹100 each.</summary>
    private static async Task<Sale> SeedCompletedSaleWithLinesAsync(World world,
        params (Guid SkuId, decimal Qty)[] lines)
    {
        var session = world.SeedSession();
        var sale = world.SeedDraftSale(session.Id, "INV-RET", "key-ret");
        foreach (var (skuId, qty) in lines)
        {
            world.SeedSaleLine(sale.Id, qty, 100m, 0m, 0m, skuId);
        }

        world.RecalculateSale(sale.Id);
        world.SeedPayment(sale.Id, "CASH", lines.Sum(l => l.Qty) * 100m, "AUTHORISED");
        var completed = await world.CompleteSaleHandler().Handle(
            new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);
        completed.IsSuccess.Should().BeTrue();
        return sale;
    }

    [Fact]
    public async Task ReturnReceived_PosSale_MarksReturned_AndTracksLineQty()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 10m));

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(sale.Id, "POS_SALE", (skuId, 4m)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Returned);
        var line = world.Lines.Items.Single(l => l.SaleId == sale.Id);
        line.QtyReturned.Should().Be(4m);
        line.RemainingToReturn.Should().Be(6m);
    }

    [Fact]
    public async Task ReturnReceived_SecondPartialReturn_Accumulates_AndStaysReturned()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 10m));
        var handler = world.ReturnReceivedHandler();

        (await handler.HandleAsync(ReturnEvent(sale.Id, "POS_SALE", (skuId, 4m)),
            CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await handler.HandleAsync(ReturnEvent(sale.Id, "POS_SALE", (skuId, 6m)),
            CancellationToken.None)).IsSuccess.Should().BeTrue();

        sale.Status.Should().Be(Sale.Returned);
        world.Lines.Items.Single(l => l.SaleId == sale.Id).QtyReturned.Should().Be(10m);
    }

    [Fact]
    public async Task ReturnReceived_Redelivery_IsNoOp_NoDoubleCount()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 10m));
        var evt = ReturnEvent(sale.Id, "POS_SALE", (skuId, 4m));
        var handler = world.ReturnReceivedHandler();

        (await handler.HandleAsync(evt, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await handler.HandleAsync(evt, CancellationToken.None)).IsSuccess.Should().BeTrue();

        world.Lines.Items.Single(l => l.SaleId == sale.Id).QtyReturned.Should().Be(4m);
    }

    [Fact]
    public async Task ReturnReceived_BeyondSoldQty_Fails_AndMutatesNothing()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 10m));
        var handler = world.ReturnReceivedHandler();
        (await handler.HandleAsync(ReturnEvent(sale.Id, "POS_SALE", (skuId, 7m)),
            CancellationToken.None)).IsSuccess.Should().BeTrue();

        // 7 already returned; 4 more exceeds the 10 sold — the repeat-return
        // guard. Returns itself never checks against the source sale.
        var over = await handler.HandleAsync(
            ReturnEvent(sale.Id, "POS_SALE", (skuId, 4m)), CancellationToken.None);

        over.IsFailure.Should().BeTrue();
        world.Lines.Items.Single(l => l.SaleId == sale.Id).QtyReturned.Should().Be(7m);
    }

    [Fact]
    public async Task ReturnReceived_SkuNeverSold_Fails()
    {
        var world = new World();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (Guid.NewGuid(), 2m));

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(sale.Id, "POS_SALE", (Guid.NewGuid(), 1m)), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        sale.Status.Should().Be(Sale.Completed);
    }

    [Fact]
    public async Task ReturnReceived_OrderSource_AcksAsNoOp()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 10m));

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(sale.Id, "ORDER", (skuId, 4m)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Completed);
        world.Lines.Items.Single(l => l.SaleId == sale.Id).QtyReturned.Should().Be(0m);
    }

    [Fact]
    public async Task ReturnReceived_VoidedSale_Fails()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 2m));
        var voided = await world.VoidSaleHandler().Handle(
            new VoidSaleCommand(sale.Id,
                new VoidSaleRequest("CUSTOMER_LEFT"), VoidActor, ApproverActor),
            CancellationToken.None);
        voided.IsSuccess.Should().BeTrue();

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(sale.Id, "POS_SALE", (skuId, 1m)), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        sale.Status.Should().Be(Sale.Voided);
    }

    [Fact]
    public async Task ReturnReceived_UnknownSale_Fails_ForRetry()
    {
        var world = new World();

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(Guid.NewGuid(), "POS_SALE", (Guid.NewGuid(), 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ReturnReceived_SkuOnTwoLines_AllocatesAcrossLines()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var sale = await SeedCompletedSaleWithLinesAsync(world, (skuId, 3m), (skuId, 5m));

        var result = await world.ReturnReceivedHandler().HandleAsync(
            ReturnEvent(sale.Id, "POS_SALE", (skuId, 6m)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var lines = world.Lines.Items.Where(l => l.SaleId == sale.Id).ToList();
        lines.Sum(l => l.QtyReturned).Should().Be(6m);
        lines.Should().OnlyContain(l => l.QtyReturned <= l.Qty);
    }

    // ------------------------------------------------------------------
    // World + fakes.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeDaySessionRepository Sessions { get; }
        public FakeSaleRepository Sales { get; }
        public FakeSaleLineRepository Lines { get; }
        public FakeSalePaymentRepository Payments { get; }
        public FakeVoidRepository Voids { get; }
        public FakeOfflineSyncQueueRepository Queue { get; }
        public FakeSyncConflictRepository Conflicts { get; }
        public FakePosAuditLogRepository Audit { get; }
        public FakeInboxStore Inbox { get; } = new();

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
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Voids.Flush);
            Uow.RegisterFlush(Queue.Flush);
            Uow.RegisterFlush(Conflicts.Flush);
            Uow.RegisterFlush(Audit.Flush);
            Uow.RegisterFlush(Inbox.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public OpenDaySessionCommandHandler OpenDaySessionHandler() =>
            new(Sessions, Uow, Outbox, Tenant, Audit);
        public CloseDaySessionCommandHandler CloseDaySessionHandler() =>
            new(Sessions, Sales, Payments, Uow, Outbox, Tenant, Queue, Conflicts, Audit);

        public CreateSaleCommandHandler CreateSaleHandler() =>
            new(Sales, Sessions, Uow);
        public AddSaleLineCommandHandler AddSaleLineHandler() =>
            new(Sales, Lines, Uow);
        public RemoveSaleLineCommandHandler RemoveSaleLineHandler() =>
            new(Sales, Lines, Uow);
        public AddSalePaymentCommandHandler AddSalePaymentHandler() =>
            new(Sales, Payments, Uow);
        public UpdateSalePaymentStatusCommandHandler UpdateSalePaymentStatusHandler() =>
            new(Payments, Uow);
        public CompleteSaleCommandHandler CompleteSaleHandler() =>
            new(Sales, Lines, Payments, Uow, Outbox, Tenant, Sessions);
        public VoidSaleCommandHandler VoidSaleHandler() =>
            new(Sales, Lines, Voids, Uow, Outbox, Tenant, Audit);
        public MarkSaleSyncedCommandHandler MarkSaleSyncedHandler() =>
            new(Sales, Uow);

        public EnqueueOfflineDocumentCommandHandler EnqueueOfflineDocumentHandler() =>
            new(Queue, Uow);
        public MarkOfflineSyncSyncedCommandHandler MarkOfflineSyncSyncedHandler() =>
            new(Queue, Uow, Outbox, Tenant);
        public MarkOfflineSyncFailedCommandHandler MarkOfflineSyncFailedHandler() =>
            new(Queue, Uow);
        public MarkOfflineSyncConflictCommandHandler MarkOfflineSyncConflictHandler() =>
            new(Queue, Conflicts, Uow, Outbox, Tenant);
        public RetryOfflineSyncCommandHandler RetryOfflineSyncHandler() =>
            new(Queue, Conflicts, Uow);

        public CreateSyncConflictCommandHandler CreateSyncConflictHandler() =>
            new(Conflicts, Uow, Outbox, Tenant);
        public ResolveSyncConflictCommandHandler ResolveSyncConflictHandler() =>
            new(Conflicts, Uow, Audit);

        public ReturnReceivedHandler ReturnReceivedHandler() =>
            new(Inbox, Sales, Lines, Uow);

        public GetDaySessionByIdQueryHandler GetDaySessionByIdHandler() => new(Sessions);
        public ListDaySessionsQueryHandler ListDaySessionsHandler() => new(Sessions);
        public GetSaleByIdQueryHandler GetSaleByIdHandler() => new(Sales);
        public ListSalesQueryHandler ListSalesHandler() => new(Sales);
        public ListSaleLinesQueryHandler ListSaleLinesHandler() => new(Sales, Lines);
        public ListSalePaymentsQueryHandler ListSalePaymentsHandler() => new(Sales, Payments);
        public GetVoidByIdQueryHandler GetVoidByIdHandler() => new(Voids);
        public ListVoidsQueryHandler ListVoidsHandler() => new(Voids);
        public GetOfflineSyncQueueEntryByIdQueryHandler GetOfflineSyncQueueEntryByIdHandler() => new(Queue);
        public ListOfflineSyncQueueQueryHandler ListOfflineSyncQueueHandler() => new(Queue);
        public GetSyncConflictByIdQueryHandler GetSyncConflictByIdHandler() => new(Conflicts);
        public ListSyncConflictsQueryHandler ListSyncConflictsHandler() => new(Conflicts);

        // -- seeds ---------------------------------------------------------

        public DaySession SeedSession(Guid? storeId = null, Guid? tillId = null, decimal openingCash = 5000m)
        {
            var session = DaySession.Create(storeId ?? StoreId, tillId ?? TillId, OpenedBy, openingCash).Value!;
            Sessions.Seed(session);
            return session;
        }

        public Sale SeedDraftSale(Guid sessionId, string invoice, string key, bool offlineCreated = false)
        {
            var sale = Sale.Create(invoice, StoreId, TillId, sessionId, null, offlineCreated, key).Value!;
            Sales.Seed(sale);
            return sale;
        }

        public SaleLine SeedSaleLine(Guid saleId, decimal qty, decimal unitPrice, decimal discount,
            decimal taxRate, Guid? skuId = null, Guid? batchId = null)
        {
            var line = SaleLine.Create(saleId, skuId ?? Guid.NewGuid(), qty, unitPrice, discount, taxRate, batchId).Value!;
            Lines.Seed(line);
            return line;
        }

        public void RecalculateSale(Guid saleId)
        {
            var sale = Sales.Items.Single(s => s.Id == saleId);
            var lines = Lines.Items.Where(l => l.SaleId == saleId).ToList();
            var recalculated = sale.Recalculate(lines);
            if (recalculated.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {recalculated.Error!.Code} — {recalculated.Error.Message}");
            }
        }

        public SalePayment SeedPayment(Guid saleId, string method, decimal amount, string status)
        {
            var payment = SalePayment.Create(saleId, method, amount, null, status).Value!;
            Payments.Seed(payment);
            return payment;
        }

        /// <summary>
        /// A DRAFT sale with one line and one payment, left DRAFT (used to
        /// prove DRAFT-only rules and the close-day exclusions).
        /// </summary>
        public Sale SeedDraftSaleWithPayment(Guid sessionId, string invoice, decimal total,
            (string Method, decimal Amount, string Status) payment)
        {
            var sale = SeedDraftSale(sessionId, invoice, "key-" + invoice);
            SeedSaleLine(sale.Id, 1m, total, 0m, 0m);
            RecalculateSale(sale.Id);
            SeedPayment(sale.Id, payment.Method, payment.Amount, payment.Status);
            return sale;
        }

        /// <summary>
        /// A sale driven through the real handlers to COMPLETED: one line
        /// (tax 0, so the line total is exactly <paramref name="total"/>)
        /// and one payment. When <paramref name="allowCompletion"/> is
        /// false the payment is recorded but the sale is left DRAFT — used
        /// to prove a FAILED payment does not count toward completion.
        /// </summary>
        public async Task<Guid> SeedCompletedSaleAsync(Guid sessionId, string invoice, decimal total,
            (string Method, decimal Amount, string Status) payment, Guid? skuId = null,
            bool allowCompletion = true)
        {
            var sale = SeedDraftSale(sessionId, invoice, "key-" + invoice);
            SeedSaleLine(sale.Id, 1m, total, 0m, 0m, skuId);
            RecalculateSale(sale.Id);
            SeedPayment(sale.Id, payment.Method, payment.Amount, payment.Status);

            if (!allowCompletion)
            {
                return sale.Id;
            }

            var completed = await CompleteSaleHandler().Handle(
                new CompleteSaleCommand(sale.Id, Actor), CancellationToken.None);
            if (completed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {completed.Error!.Code} — {completed.Error.Message}");
            }

            return sale.Id;
        }

        public OfflineSyncQueue SeedQueueEntry(string documentType, Guid documentId)
        {
            var entry = OfflineSyncQueue.Create(documentType, documentId, "{}").Value!;
            Queue.Seed(entry);
            return entry;
        }

        public SyncConflict SeedConflict(string documentType, Guid documentId)
        {
            var conflict = SyncConflict.Create(documentType, documentId, null, null).Value!;
            Conflicts.Seed(conflict);
            return conflict;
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
    public List<DaySession> Sessions { get; } = new();
    public List<Sale> Sales { get; } = new();
    public List<SaleLine> Lines { get; } = new();
    public List<SalePayment> Payments { get; } = new();
    public List<Domain.Void> Voids { get; } = new();
    public List<OfflineSyncQueue> Queue { get; } = new();
    public List<SyncConflict> Conflicts { get; } = new();
    public List<PosAuditLog> AuditLogs { get; } = new();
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
/// not see entities added but not yet saved. AddSaleLine relies on that —
/// it adds the line, lists the sale's lines, then adds the new line to the
/// list before recalculating; a naive fake would double-count the new
/// line. <see cref="Remove"/> takes effect immediately (EF Core queries
/// exclude Deleted entities), and <see cref="Seed"/> bypasses staging for
/// test seeds.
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
/// in-memory repository typed to that aggregate's interface. The handler
/// constructors take the aggregate interfaces, not IRepository&lt;T&gt;.
/// </summary>
internal sealed class FakeDaySessionRepository : InMemoryRepository<DaySession>, IDaySessionRepository
{
    public FakeDaySessionRepository(List<DaySession> store) : base(store)
    {
    }
}

internal sealed class FakeSaleRepository : InMemoryRepository<Sale>, ISaleRepository
{
    private readonly List<SalePayment> _payments;

    public FakeSaleRepository(List<Sale> store, List<SalePayment> payments) : base(store)
    {
        _payments = payments;
    }

    public Task<decimal> GetExpectedCashAsync(DaySession session, CancellationToken ct = default)
    {
        var cash = Items
            .Where(s => s.DaySessionId == session.Id && s.Status == Sale.Completed)
            .Sum(s => Math.Min(
                _payments.Where(p => p.SaleId == s.Id && p.Method == SalePayment.Cash
                    && SalePayment.CountsTowardTotal(p.Status)).Sum(p => p.Amount),
                s.GrandTotal));
        return Task.FromResult(session.OpeningCash + cash);
    }

    public Task<int> CountDraftsAsync(Guid daySessionId, CancellationToken ct = default) =>
        Task.FromResult(Items.Count(s => s.DaySessionId == daySessionId && s.Status == Sale.Draft));
}

internal sealed class FakeSaleLineRepository : InMemoryRepository<SaleLine>, ISaleLineRepository
{
    public FakeSaleLineRepository(List<SaleLine> store) : base(store)
    {
    }
}

internal sealed class FakeSalePaymentRepository : InMemoryRepository<SalePayment>, ISalePaymentRepository
{
    public FakeSalePaymentRepository(List<SalePayment> store) : base(store)
    {
    }

    public Task<decimal> SumCountingTowardTotalAsync(Guid saleId, CancellationToken ct = default) =>
        Task.FromResult(Items.Where(p => p.SaleId == saleId
            && SalePayment.CountsTowardTotal(p.Status)).Sum(p => p.Amount));
}

internal sealed class FakeVoidRepository : InMemoryRepository<Domain.Void>, IVoidRepository
{
    public FakeVoidRepository(List<Domain.Void> store) : base(store)
    {
    }
}

internal sealed class FakeOfflineSyncQueueRepository : InMemoryRepository<OfflineSyncQueue>, IOfflineSyncQueueRepository
{
    private readonly List<Sale> _sales;

    public FakeOfflineSyncQueueRepository(List<OfflineSyncQueue> store, List<Sale> sales) : base(store)
    {
        _sales = sales;
    }

    public Task<int> CountUnsyncedForSessionAsync(Guid daySessionId, CancellationToken ct = default)
    {
        var saleIds = _sales.Where(s => s.DaySessionId == daySessionId).Select(s => s.Id).ToHashSet();
        return Task.FromResult(Items.Count(q => q.Status != OfflineSyncQueue.Synced
            && saleIds.Contains(q.DocumentId)));
    }
}

internal sealed class FakeSyncConflictRepository : InMemoryRepository<SyncConflict>, ISyncConflictRepository
{
    private readonly List<Sale> _sales;

    public FakeSyncConflictRepository(List<SyncConflict> store, List<Sale> sales) : base(store)
    {
        _sales = sales;
    }

    public Task<int> CountOpenForSessionAsync(Guid daySessionId, CancellationToken ct = default)
    {
        var saleIds = _sales.Where(s => s.DaySessionId == daySessionId).Select(s => s.Id).ToHashSet();
        return Task.FromResult(Items.Count(c => c.Status == SyncConflict.Open
            && saleIds.Contains(c.DocumentId)));
    }
}

internal sealed class FakePosAuditLogRepository : InMemoryRepository<PosAuditLog>, IPosAuditLogRepository
{
    public FakePosAuditLogRepository(List<PosAuditLog> store) : base(store)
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

/// <summary>
/// In-memory inbox with EF-like staging: a recorded event id only becomes
/// durable on SaveChanges (Flush). One fake-only difference: in production
/// a failed handler's scope is disposed, discarding the staged inbox row
/// so the redelivery retries cleanly; here the staged id stays pending for
/// the World's lifetime, so no test redelivers a failed event in one World.
/// </summary>
internal sealed class FakeInboxStore : IInboxStore
{
    private readonly HashSet<string> _committed = new();
    private readonly HashSet<string> _pending = new();

    public Task<bool> TryRecordAsync(string eventId, Guid tenantId,
        CancellationToken ct = default)
    {
        if (_committed.Contains(eventId) || _pending.Contains(eventId))
        {
            return Task.FromResult(false);
        }

        _pending.Add(eventId);
        return Task.FromResult(true);
    }

    public void Flush()
    {
        _committed.UnionWith(_pending);
        _pending.Clear();
    }
}

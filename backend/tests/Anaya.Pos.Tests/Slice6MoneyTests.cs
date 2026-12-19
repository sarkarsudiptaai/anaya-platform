using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.DaySessions;
using Anaya.Pos.Application.Commands.Lifecycle;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Slice 6 POS money authority + lifecycle/cash (S-E2.3–S-E2.10, S-E2.14,
/// S-E5.3–S-E5.12): server price/tax from the master pack, fail-closed
/// HSN, discount cap, tender rules, hold/recall, shift, drawer movements
/// in expected cash, blind close + Z, invoice series, bill discount
/// proration, promotion, line-void evidence, training exclusion.
/// </summary>
public sealed class Slice6MoneyTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid PriceListId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();
    private static readonly Guid CashierId = Guid.NewGuid();
    private static readonly Guid ManagerId = Guid.NewGuid();

    private static PosActor Cashier => PosActor.Unrestricted(CashierId,
        "pos.sell", "pos.day.open", "pos.hold", "pos.drawer");
    private static PosActor Manager => PosActor.Unrestricted(ManagerId,
        "pos.sell", "pos.day.close", "pos.day.close.override",
        "pos.price.override", "pos.tax.override", "pos.discount.override",
        "pos.drawer", "pos.reprint", "pos.void", "pos.void.approve");

    private sealed class FakeShifts : InMemoryRepository<ShiftSession>,
        Anaya.Pos.Application.Repositories.IShiftSessionRepository { }
    private sealed class FakeMovements : InMemoryRepository<CashMovement>,
        Anaya.Pos.Application.Repositories.ICashMovementRepository { }
    private sealed class FakeReports : InMemoryRepository<DayCloseReport>,
        Anaya.Pos.Application.Repositories.IDayCloseReportRepository { }
    private sealed class FakeSeries : InMemoryRepository<InvoiceSeries>,
        Anaya.Pos.Application.Repositories.IInvoiceSeriesRepository { }
    private sealed class FakeLineVoids : InMemoryRepository<SaleLineVoid>,
        Anaya.Pos.Application.Repositories.ISaleLineVoidRepository { }

    private sealed class World
    {
        public FakeDaySessionRepository Sessions { get; } = new(new List<DaySession>());
        public FakeSaleRepository Sales { get; }
        public FakeSaleLineRepository Lines { get; } = new(new List<SaleLine>());
        public FakeSalePaymentRepository Payments { get; } = new(new List<SalePayment>());
        public FakePosAuditLogRepository Audit { get; } = new(new List<PosAuditLog>());
        public Slice4DeviceSyncTests.FakePack Pack { get; } = new();
        public Slice4DeviceSyncTests.FakeAssignments Assignments { get; } = new();
        public FakeShifts Shifts { get; } = new();
        public FakeMovements Movements { get; } = new();
        public FakeReports Reports { get; } = new();
        public FakeSeries Series { get; } = new();
        public FakeLineVoids LineVoids { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public DaySession Session { get; }

        public World(bool seedPack = true)
        {
            Sales = new FakeSaleRepository(new List<Sale>(), Payments.Items.ToList());
            // FakeSaleRepository reads its own payment list; share the store.
            Sales = new FakeSaleRepository(new List<Sale>(),
                (List<SalePayment>)typeof(InMemoryRepository<SalePayment>)
                    .GetField("_store", System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Instance)!
                    .GetValue(Payments)!);
            Session = DaySession.Create(StoreId, TillId, CashierId, 1000m,
                DateOnly.FromDateTime(DateTime.UtcNow)).Value!;
            Sessions.Seed(Session);
            Assignments.Seed(StorePriceListAssignment.Create(StoreId,
                PriceListId, null).Value!);
            if (seedPack)
            {
                Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Sku,
                    SkuId, SkuId,
                    $$"""{"skuId":"{{SkuId}}","skuCode":"SKU1","name":"Rice","hsnCode":"1006","isActive":true}""",
                    true, false));
                Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Hsn,
                    Guid.NewGuid(), null,
                    """{"hsnCode":"1006","gstRate":5}""", true, false));
                Pack.Items.Add(MasterPackItem.Create(
                    MasterPackItem.PriceListScope(PriceListId),
                    MasterPackItem.Price, SkuId, SkuId,
                    $$"""{"skuId":"{{SkuId}}","priceListId":"{{PriceListId}}","mrp":120,"sellingPrice":105}""",
                    true, false));
            }
            Uow.RegisterFlush(Sessions.Flush);
            Uow.RegisterFlush(Sales.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Audit.Flush);
            Uow.RegisterFlush(Shifts.Flush);
            Uow.RegisterFlush(Movements.Flush);
            Uow.RegisterFlush(Reports.Flush);
            Uow.RegisterFlush(Series.Flush);
            Uow.RegisterFlush(LineVoids.Flush);
        }

        public async Task<SaleResponse> DraftSaleAsync(bool training = false)
        {
            var actor = training
                ? PosActor.Unrestricted(ManagerId, "pos.sell", "pos.training")
                : Cashier;
            var result = await new CreateSaleCommandHandler(Sales, Sessions,
                Uow, shifts: Shifts).Handle(new CreateSaleCommand(
                new CreateSaleRequest("AUTO", StoreId, TillId, Session.Id,
                    null, false, Guid.NewGuid().ToString("N"), training),
                actor), default);
            result.IsSuccess.Should().BeTrue(result.Error?.Message);
            return result.Value!;
        }

        public Task<Result<SaleLineResponse>> AddLineAsync(Guid saleId,
            AddSaleLineRequest request, PosActor? actor = null,
            PosActor? approver = null) =>
            new AddSaleLineCommandHandler(Sales, Lines, Uow, pack: Pack,
                assignments: Assignments, audit: Audit).Handle(
                new AddSaleLineCommand(saleId, request, actor ?? Cashier,
                    approver), default);
    }

    [Fact]
    public async Task ClientPrice001_BillsAtServerPrice_WithInclusiveTaxSplit()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        var line = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 2, 0.01m, 0, 0, null));
        line.IsSuccess.Should().BeTrue(line.Error?.Message);
        line.Value!.UnitPrice.Should().Be(105m); // master, not ₹0.01
        line.Value.ClientUnitPrice.Should().Be(0.01m);
        line.Value.PriceSource.Should().Be("SERVER_PACK");
        line.Value.TaxRate.Should().Be(5m);
        line.Value.HsnCode.Should().Be("1006");
        // Inclusive: 210 gross, taxable 200, tax 10 split CGST/SGST 5/5.
        line.Value.TaxableValue.Should().Be(200m);
        line.Value.TaxAmount.Should().Be(10m);
        line.Value.CgstAmount.Should().Be(5m);
        line.Value.SgstAmount.Should().Be(5m);
        line.Value.LineTotal.Should().Be(210m);
    }

    [Fact]
    public async Task UnknownHsn_FailsLoudly_NeverSilentZero_OverrideNeedsManager()
    {
        var w = new World(seedPack: false);
        w.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Sku,
            SkuId, SkuId,
            $$"""{"skuId":"{{SkuId}}","hsnCode":"9999","isActive":true}""",
            true, false));
        var sale = await w.DraftSaleAsync();
        var blocked = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 1, 100, 0, 0, null));
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Message.Should().Contain("never silent 0%");

        var overridden = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 1, 100, 0, 0, null, OverridePrice: 118m,
            OverrideTaxRate: 18m, OverrideReason: "HSN master pending"),
            approver: Manager);
        overridden.IsSuccess.Should().BeTrue(overridden.Error?.Message);
        overridden.Value!.PriceSource.Should().Be("MANAGER_OVERRIDE");
        overridden.Value.TaxAmount.Should().Be(18m);
        w.Audit.Items.Should().Contain(a =>
            a.Action == PosAuditLog.PriceOverride);
    }

    [Fact]
    public async Task DiscountAboveCashierCap_Blocked_ThenManagerApproves()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        var blocked = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 1, 105, 50, 5, null, DiscountReasonCode: "DAMAGED"));
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Message.Should().Contain("cashier cap");
        var noReason = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 1, 105, 5, 5, null));
        noReason.IsFailure.Should().BeTrue();
        var approved = await w.AddLineAsync(sale.Id, new AddSaleLineRequest(
            SkuId, 1, 105, 50, 5, null, DiscountReasonCode: "DAMAGED"),
            approver: Manager);
        approved.IsSuccess.Should().BeTrue(approved.Error?.Message);
    }

    [Fact]
    public async Task TenderRules_NonCashCap_UniqueReference_CaptureBeforeComplete()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        await w.AddLineAsync(sale.Id, new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null));
        var pay = new AddSalePaymentCommandHandler(w.Sales, w.Payments, w.Uow);
        var overpay = await pay.Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("UPI", 200, "UPI-1", null), Cashier), default);
        overpay.IsFailure.Should().BeTrue();
        overpay.Error!.Message.Should().Contain("change is");
        var noRef = await pay.Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("UPI", 105, null, null), Cashier), default);
        noRef.IsFailure.Should().BeTrue();
        var ok = await pay.Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("UPI", 105, "UPI-1", null), Cashier), default);
        ok.IsSuccess.Should().BeTrue(ok.Error?.Message);
        var duplicate = await pay.Handle(new AddSalePaymentCommand(sale.Id,
            new AddSalePaymentRequest("UPI", 1, "UPI-1", null), Cashier), default);
        duplicate.IsFailure.Should().BeTrue();

        var complete = new CompleteSaleCommandHandler(w.Sales, w.Lines,
            w.Payments, w.Uow, w.Outbox, new FixedTenantProvider(Guid.NewGuid()),
            w.Sessions, w.Series);
        var uncaptured = await complete.Handle(
            new CompleteSaleCommand(sale.Id, Cashier), default);
        uncaptured.IsFailure.Should().BeTrue();
        uncaptured.Error!.Message.Should().Contain("AUTHORISED");
        w.Payments.Items[0].ChangeStatus(SalePayment.Captured);
        var done = await complete.Handle(
            new CompleteSaleCommand(sale.Id, Cashier), default);
        done.IsSuccess.Should().BeTrue(done.Error?.Message);
        done.Value!.InvoiceNumber.Should().StartWith("INV/");
        done.Value.InvoiceSerial.Should().Be(1);
    }

    [Fact]
    public async Task HoldRecall_CrossTill_AndShiftAttribution()
    {
        var w = new World();
        var shift = await new OpenShiftCommandHandler(w.Shifts, w.Sessions,
            w.Uow, w.Audit).Handle(new OpenShiftCommand(
            new OpenShiftRequest(w.Session.Id, 500), Cashier), default);
        shift.IsSuccess.Should().BeTrue(shift.Error?.Message);
        var sale = await w.DraftSaleAsync();
        sale.CashierId.Should().Be(CashierId);
        sale.ShiftId.Should().Be(shift.Value!.Id);
        await w.AddLineAsync(sale.Id, new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null));
        var held = await new HoldSaleCommandHandler(w.Sales, w.Uow, w.Audit)
            .Handle(new HoldSaleCommand(sale.Id,
                new HoldSaleRequest("Customer fetching wallet", "HOLD1"),
                Cashier), default);
        held.Value!.Status.Should().Be(Sale.Held);
        var wrongCode = await new RecallSaleCommandHandler(w.Sales,
            w.Sessions, w.Uow, w.Audit).Handle(new RecallSaleCommand(sale.Id,
            new RecallSaleRequest("WRONG", null), Cashier), default);
        wrongCode.IsFailure.Should().BeTrue();
        var recalled = await new RecallSaleCommandHandler(w.Sales,
            w.Sessions, w.Uow, w.Audit).Handle(new RecallSaleCommand(sale.Id,
            new RecallSaleRequest("HOLD1", w.Session.Id), Cashier), default);
        recalled.Value!.Status.Should().Be(Sale.Draft);
        var closedShift = await new CloseShiftCommandHandler(w.Shifts,
            w.Sales, w.Uow, w.Audit).Handle(new CloseShiftCommand(
            shift.Value.Id, new CloseShiftRequest(500, "handover"), Cashier),
            default);
        closedShift.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task BlindClose_ExpectedIncludesMovements_VarianceGoverned_ZFrozen()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        await w.AddLineAsync(sale.Id, new AddSaleLineRequest(SkuId, 2, 105, 0, 5, null));
        await new AddSalePaymentCommandHandler(w.Sales, w.Payments, w.Uow)
            .Handle(new AddSalePaymentCommand(sale.Id,
                new AddSalePaymentRequest("CASH", 250, null, null), Cashier),
                default);
        await new CompleteSaleCommandHandler(w.Sales, w.Lines, w.Payments,
            w.Uow, w.Outbox, new FixedTenantProvider(Guid.NewGuid()),
            w.Sessions, w.Series).Handle(
            new CompleteSaleCommand(sale.Id, Cashier), default);
        // Refund + payout out of the drawer.
        var movements = new RecordCashMovementCommandHandler(w.Movements,
            w.Sessions, w.Uow, audit: w.Audit);
        (await movements.Handle(new RecordCashMovementCommand(
            new RecordCashMovementRequest(w.Session.Id, "REFUND_CASH", 105,
                "Return refund", sale.InvoiceNumber), Cashier), default))
            .IsSuccess.Should().BeTrue();
        (await movements.Handle(new RecordCashMovementCommand(
            new RecordCashMovementRequest(w.Session.Id, "PETTY", 50,
                "Tea", null), Cashier), default)).IsSuccess.Should().BeTrue();
        // Expected = 1000 opening + 210 cash sale - 105 refund - 50 petty.
        var close = new CloseDaySessionCommandHandler(w.Sessions, w.Sales,
            w.Payments, w.Uow, w.Outbox,
            new FixedTenantProvider(Guid.NewGuid()), audit: w.Audit,
            movements: w.Movements, reports: w.Reports, lines: w.Lines);
        var shortCount = await close.Handle(new CloseDaySessionCommand(
            w.Session.Id, new CloseDaySessionRequest(900), Manager), default);
        shortCount.IsFailure.Should().BeTrue();
        shortCount.Error!.Message.Should().Contain("variance");
        var closed = await close.Handle(new CloseDaySessionCommand(
            w.Session.Id, new CloseDaySessionRequest(1055, null,
                """{"500":2,"50":1,"5":1}"""), Manager), default);
        closed.IsSuccess.Should().BeTrue(closed.Error?.Message);
        closed.Value!.ExpectedCash.Should().Be(1055m);
        closed.Value.Variance.Should().Be(0m);
        closed.Value.ZNumber.Should().Be(1);
        w.Reports.Items.Should().ContainSingle()
            .Which.Snapshot.Should().Contain("REFUND_CASH");
    }

    [Fact]
    public async Task BillDiscount_ProratesExactly_AndPromotionRecordsCode()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        await w.AddLineAsync(sale.Id, new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null));
        await w.AddLineAsync(sale.Id, new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null));
        var discounted = await new BillDiscountCommandHandler(w.Sales,
            w.Lines, w.Uow, w.Audit).Handle(new BillDiscountCommand(sale.Id,
            new BillDiscountRequest(21, "FESTIVE"), Manager), default);
        discounted.IsSuccess.Should().BeTrue(discounted.Error?.Message);
        discounted.Value!.DiscountTotal.Should().Be(21m);
        discounted.Value.GrandTotal.Should().Be(189m);

        w.Pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Promotion,
            Guid.NewGuid(), null,
            """{"code":"SAVE10","status":"ACTIVE","percentOff":10}""",
            true, false));
        var sale2 = await w.DraftSaleAsync();
        await w.AddLineAsync(sale2.Id, new AddSaleLineRequest(SkuId, 2, 105, 0, 5, null));
        var promo = await new ApplyPromotionCommandHandler(w.Sales, w.Lines,
            w.Uow, w.Pack, w.Audit).Handle(new ApplyPromotionCommand(sale2.Id,
            new ApplyPromotionRequest("SAVE10"), Cashier), default);
        promo.IsSuccess.Should().BeTrue(promo.Error?.Message);
        promo.Value!.DiscountTotal.Should().Be(21m);
        w.Lines.Items.Should().Contain(l => l.PromotionCode == "SAVE10");
    }

    [Fact]
    public async Task LineRemoval_RetainsVoidEvidence_TrainingExcludedFromStock()
    {
        var w = new World();
        var sale = await w.DraftSaleAsync();
        var line = await w.AddLineAsync(sale.Id,
            new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null));
        var removed = await new RemoveSaleLineCommandHandler(w.Sales, w.Lines,
            w.Uow, w.LineVoids, w.Audit).Handle(new RemoveSaleLineCommand(
            sale.Id, line.Value!.Id, Cashier, "WRONG_ITEM"), default);
        removed.IsSuccess.Should().BeTrue();
        w.LineVoids.Items.Should().ContainSingle()
            .Which.Reason.Should().Be("WRONG_ITEM");

        var training = await w.DraftSaleAsync(training: true);
        await w.AddLineAsync(training.Id,
            new AddSaleLineRequest(SkuId, 1, 105, 0, 5, null),
            actor: PosActor.Unrestricted(ManagerId, "pos.sell", "pos.training"));
        await new AddSalePaymentCommandHandler(w.Sales, w.Payments, w.Uow)
            .Handle(new AddSalePaymentCommand(training.Id,
                new AddSalePaymentRequest("CASH", 105, null, null), Manager),
                default);
        var done = await new CompleteSaleCommandHandler(w.Sales, w.Lines,
            w.Payments, w.Uow, w.Outbox,
            new FixedTenantProvider(Guid.NewGuid()), w.Sessions, w.Series,
            audit: w.Audit).Handle(
            new CompleteSaleCommand(training.Id, Manager), default);
        done.IsSuccess.Should().BeTrue(done.Error?.Message);
        done.Value!.InvoiceSerial.Should().BeNull();
        w.Outbox.Written.Should().NotContain(e =>
            e.EventType == "PosSaleCompleted");
    }

    [Fact]
    public void InclusiveBackCalc_InterStateIgst_AndPackMultiplier()
    {
        var line = SaleLine.CreateAuthoritative(Guid.NewGuid(), SkuId, 1,
            118m, 0, 18m, null, "8517", taxInclusive: true,
            interState: true, cessRate: 0, "SERVER_PACK", PriceListId, 7,
            118m, null, packMultiplier: 12).Value!;
        line.TaxableValue.Should().Be(100m);
        line.IgstAmount.Should().Be(18m);
        line.CgstAmount.Should().Be(0m);
        line.BaseQty.Should().Be(12m);
        DenominationCounter.Sum("""{"500":2,"100":3}""").Should().Be(1300m);
        DenominationCounter.Sum("nonsense").Should().BeNull();
        InvoiceSeries.FinancialYearFor(new DateOnly(2026, 12, 19))
            .Should().Be("2026-27");
    }
}

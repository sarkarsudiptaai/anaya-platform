using System.Linq.Expressions;
using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Exchanges;
using Anaya.Returns.Application.Commands.Inspections;
using Anaya.Returns.Application.Commands.Refunds;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Queries.Exchanges;
using Anaya.Returns.Application.Queries.Inspections;
using Anaya.Returns.Application.Queries.Refunds;
using Anaya.Returns.Application.Queries.Returns;
using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Returns.Tests;

/// <summary>
/// Handler tests for the Returns service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the return lifecycle (RECEIVED → UNDER_INSPECTION → one of RESTOCKED /
/// EXCHANGED / REFUNDED / DISPOSED → CLOSED), the single-outcome model (a
/// return that took one outcome cannot take another), the line accounting
/// (restocked + disposed = returned before EVERY outcome, exchange and
/// refund included since 2026-12-19), the refund cap (the ReturnedValue
/// snapshot stored on the lines, cumulative across non-FAILED refunds,
/// freed when a refund fails), the receiving store required at receipt, the
/// outstanding-refund block on restock/dispose/exchange, idempotency replay,
/// and that every outbox write forwards the entity's real id (the Catalog v1
/// Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Returns.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets; Returns owns the return document —
/// it never touches stock quantities directly; the stock movement is an
/// Inventory matter, driven by the ReturnReceived / ReturnRestocked /
/// ReturnDisposed events carrying the lines):
///   Commands (14): CreateReturn, Add/Remove/UpdateReturnLine,
///     StartInspection, MarkRestocked, MarkDisposed, CloseReturn,
///     CreateInspection, CreateRefund, Approve/Process/FailRefund,
///     CreateExchange.
///   Queries (9): Get/ListReturn(s), ListReturnLines, Get/ListInspection(s),
///     Get/ListRefund(s), Get/ListExchange(s).
///   Consumers (0): Returns publishes only — a return is created through
///     this API by the operator/till, referencing the source sale or order
///     by id; it needs no inbound event to exist. IInboxStore exists only
///     because Infrastructure's EfInboxStore implements it (the Warehouse
///     lesson); the DB tests still prove it records exactly once.
///   Outbox events (6, Shared.Contracts): ReturnReceived (aggregate
///     "Return"), ReturnInspected (aggregate "Return"), ReturnRestocked
///     (aggregate "Return"), ReturnDisposed (aggregate "Return"),
///     ReturnRefunded (aggregate "Return"), ReturnExchanged (aggregate
///     "Return"). DRAFT creation does not exist here — a return is created
///     with its lines in one call, because the goods are physically in the
///     store at receipt. No event on close (bookkeeping, like Orders'),
///     on adding/removing/updating a line, or on creating/approving/failing
///     a refund (the money moves at processing, not at creation).
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The one place that bites
///     is CreateExchange: it adds the exchange row before marking the
///     return EXCHANGED, so a failed mark (impossible after the status
///     check, but a test must not rely on it) would leave the row added.
///     No test asserts exchange state after a failed create-exchange — it
///     asserts the failure result instead.
///   A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // CreateReturn.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReturn_Succeeds_EmitsReturnReceived_WithRealId_AndLines()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", Return.SourcePosSale, Guid.NewGuid(), storeId, null,
                "DAMAGED", Today, "key-1",
                new[] { new AddReturnLineRequest(skuId, 2m, ReturnLine.Good, 660m) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReturnNumber.Should().Be("RET-1001");
        result.Value.Status.Should().Be(Return.Received);
        world.Returns.Items.Should().ContainSingle();
        world.Lines.Items.Should().ContainSingle();
        world.Lines.Items[0].ReturnId.Should().Be(result.Value.Id);
        world.Lines.Items[0].SkuId.Should().Be(skuId);
        world.Lines.Items[0].QtyReturned.Should().Be(2m);
        // The ReturnedValue snapshot is stored at receipt (the refund cap).
        world.Lines.Items[0].ReturnedValue.Should().Be(660m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Return");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ReturnReceived));
        var evt = (ReturnReceived)payload;
        evt.ReturnId.Should().Be(result.Value.Id);
        evt.ReturnNumber.Should().Be("RET-1001");
        evt.SourceType.Should().Be(Return.SourcePosSale);
        evt.StoreId.Should().Be(storeId);
        evt.TenantId.Should().Be(world.TenantId);
        evt.Lines.Should().ContainSingle();
        evt.Lines[0].SkuId.Should().Be(skuId);
        evt.Lines[0].QtyReturned.Should().Be(2m);
        evt.Lines[0].QtyRestocked.Should().Be(0m);
        evt.Lines[0].QtyDisposed.Should().Be(0m);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateReturn_DuplicateNumber_ReturnsConflict()
    {
        var world = new World();
        world.SeedReturn("RET-1001");

        var duplicate = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
                "DAMAGED", Today, "key-2",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good) })),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Returns.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateReturn_RepeatedIdempotencyKey_ReturnsOriginal_NoSecondRow_NoSecondEvent()
    {
        var world = new World();
        var original = world.SeedReturn("RET-1001", key: "key-1");

        var replay = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1002", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
                "DAMAGED", Today, "key-1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good) })),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(original.Id);
        replay.Value.ReturnNumber.Should().Be("RET-1001");
        world.Returns.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateReturn_UnknownSource_StillSucceeds_CrossServiceIdNotValidated()
    {
        var world = new World();

        // The source sale/order lives in another service's database; this
        // service records the id, it never looks it up.
        var result = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", Return.SourceOrder, Guid.NewGuid(), Guid.NewGuid(), null,
                "WRONG_ITEM", Today, "key-1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SourceType.Should().Be(Return.SourceOrder);
    }

    [Fact]
    public async Task CreateReturn_BadSourceType_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", "WEB", Guid.NewGuid(), null, null,
                "DAMAGED", Today, "key-1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateReturn_MissingStore_ReturnsValidation_NoRowNoEvent()
    {
        // Required at receipt since 2026-12-19 (integration pass §7.2(a)):
        // Inventory cannot quarantine goods into a guessed store.
        var world = new World();

        var missing = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", Return.SourcePosSale, Guid.NewGuid(), null, null,
                "DAMAGED", Today, "key-1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, 330m) })),
            CancellationToken.None);
        var empty = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.Empty, null,
                "DAMAGED", Today, "key-1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, 330m) })),
            CancellationToken.None);

        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("validation");
        empty.IsFailure.Should().BeTrue();
        world.Returns.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Return lines.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddReturnLine_ToReceived_Succeeds_NoEvent()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");

        var result = await world.AddReturnLineHandler().Handle(
            new AddReturnLineCommand(ret.Id,
                new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Damaged)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReturnId.Should().Be(ret.Id);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AddReturnLine_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AddReturnLineHandler().Handle(
            new AddReturnLineCommand(Guid.NewGuid(),
                new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddReturnLine_AfterInspectionStarts_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.AddReturnLineHandler().Handle(
            new AddReturnLineCommand(ret.Id,
                new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddReturnLine_ZeroQty_ReturnsFailure()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");

        var result = await world.AddReturnLineHandler().Handle(
            new AddReturnLineCommand(ret.Id,
                new AddReturnLineRequest(Guid.NewGuid(), 0m, ReturnLine.Good)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveReturnLine_WithTwoLines_Succeeds()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line1 = world.SeedReturnLine(ret.Id);
        world.SeedReturnLine(ret.Id);

        var result = await world.RemoveReturnLineHandler().Handle(
            new RemoveReturnLineCommand(ret.Id, line1.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Lines.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveReturnLine_LastLine_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line = world.SeedReturnLine(ret.Id);

        var result = await world.RemoveReturnLineHandler().Handle(
            new RemoveReturnLineCommand(ret.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Lines.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveReturnLine_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RemoveReturnLineHandler().Handle(
            new RemoveReturnLineCommand(Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveReturnLine_LineOfAnotherReturn_ReturnsNotFound()
    {
        var world = new World();
        var ret1 = world.SeedReturn("RET-1001");
        var ret2 = world.SeedReturn("RET-1002");
        var line = world.SeedReturnLine(ret2.Id);
        world.SeedReturnLine(ret1.Id);
        world.SeedReturnLine(ret1.Id);

        var result = await world.RemoveReturnLineHandler().Handle(
            new RemoveReturnLineCommand(ret1.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveReturnLine_AfterInspectionStarts_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line = world.SeedReturnLine(ret.Id);
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.RemoveReturnLineHandler().Handle(
            new RemoveReturnLineCommand(ret.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateReturnLine_WhileUnderInspection_Succeeds()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line = world.SeedReturnLine(ret.Id, qty: 2m);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 1m, 1m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Condition.Should().Be(ReturnLine.Damaged);
        result.Value.QtyRestocked.Should().Be(1m);
        result.Value.QtyDisposed.Should().Be(1m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateReturnLine_WhileReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line = world.SeedReturnLine(ret.Id, qty: 2m);

        var result = await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateReturnLine_OverAccounted_ReturnsFailure()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        var line = world.SeedReturnLine(ret.Id, qty: 2m);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        line.QtyRestocked.Should().Be(0m);
        line.QtyDisposed.Should().Be(0m);
    }

    [Fact]
    public async Task UpdateReturnLine_UnknownLine_ReturnsNotFound()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, Guid.NewGuid(),
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // StartInspection.
    // ------------------------------------------------------------------

    [Fact]
    public async Task StartInspection_FromReceived_Succeeds_NoEvent()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);

        var result = await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Return.UnderInspection);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task StartInspection_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task StartInspection_WithNoLines_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");

        var result = await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        ret.Status.Should().Be(Return.Received);
    }

    [Fact]
    public async Task StartInspection_Twice_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // MarkRestocked.
    // ------------------------------------------------------------------

    [Fact]
    public async Task MarkRestocked_HappyPath_EmitsReturnRestocked_WithFinalLines()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 1m, 1m)),
            CancellationToken.None);

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Return.Restocked);
        // Two outbox rows by now: ReturnInspected (from the seed) plus
        // ReturnRestocked (from the outcome).
        world.Outbox.Written.Should().HaveCount(2);
        var restocked = world.Outbox.Written
            .Select(w => w.Payload).OfType<ReturnRestocked>().Single();
        restocked.ReturnId.Should().Be(ret.Id);
        restocked.Lines.Should().ContainSingle();
        restocked.Lines[0].QtyReturned.Should().Be(2m);
        restocked.Lines[0].QtyRestocked.Should().Be(1m);
        restocked.Lines[0].QtyDisposed.Should().Be(1m);
        restocked.Lines[0].Condition.Should().Be(ReturnLine.Damaged);
        world.Outbox.Written
            .Where(w => w.EventType == nameof(ReturnRestocked))
            .Should().ContainSingle()
            .Which.AggregateType.Should().Be("Return");
        world.Outbox.Written
            .Single(w => w.EventType == nameof(ReturnRestocked))
            .AggregateId.Should().Be(ret.Id);
    }

    [Fact]
    public async Task MarkRestocked_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkRestocked_FromReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkRestocked_WithoutRestockInspection_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(
            qty: 2m, inspectionResult: Inspection.Dispose);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 0m, 2m)),
            CancellationToken.None);

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public async Task MarkRestocked_LineNotFullyAccounted_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkRestocked_NothingRestocked_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 0m, 2m)),
            CancellationToken.None);

        var result = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkRestocked_WithOutstandingRefund_ReturnsValidation_ThenSucceedsAfterFail()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id, new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        refund.IsSuccess.Should().BeTrue();

        var blocked = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("validation");

        var failed = await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);
        failed.IsSuccess.Should().BeTrue();

        var restocked = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);
        restocked.IsSuccess.Should().BeTrue();
        restocked.Value!.Status.Should().Be(Return.Restocked);
    }

    [Fact]
    public async Task MarkRestocked_Twice_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        var again = await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // MarkDisposed.
    // ------------------------------------------------------------------

    [Fact]
    public async Task MarkDisposed_HappyPath_EmitsReturnDisposed()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(
            qty: 2m, inspectionResult: Inspection.Dispose);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 0m, 2m)),
            CancellationToken.None);

        var result = await world.MarkDisposedHandler().Handle(
            new MarkDisposedCommand(ret.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Return.Disposed);
        // Two outbox rows by now: ReturnInspected (from the seed) plus
        // ReturnDisposed (from the outcome).
        world.Outbox.Written.Should().HaveCount(2);
        var disposed = world.Outbox.Written
            .Select(w => w.Payload).OfType<ReturnDisposed>().Single();
        disposed.ReturnId.Should().Be(ret.Id);
        disposed.Lines[0].QtyDisposed.Should().Be(2m);
        disposed.Lines[0].QtyRestocked.Should().Be(0m);
        world.Outbox.Written
            .Single(w => w.EventType == nameof(ReturnDisposed))
            .AggregateId.Should().Be(ret.Id);
    }

    [Fact]
    public async Task MarkDisposed_WithoutDisposeInspection_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);

        var result = await world.MarkDisposedHandler().Handle(
            new MarkDisposedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkDisposed_AnythingRestocked_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(
            qty: 2m, inspectionResult: Inspection.Dispose);
        // A DISPOSE inspection exists, but one unit was restocked: the
        // return takes the restock outcome instead.
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 1m, 1m)),
            CancellationToken.None);

        var result = await world.MarkDisposedHandler().Handle(
            new MarkDisposedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkDisposed_NothingDisposed_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(
            qty: 2m, inspectionResult: Inspection.Dispose);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 0m, 0m)),
            CancellationToken.None);

        var result = await world.MarkDisposedHandler().Handle(
            new MarkDisposedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkDisposed_WithOutstandingRefund_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(
            qty: 2m, inspectionResult: Inspection.Dispose);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Damaged, 0m, 2m)),
            CancellationToken.None);
        await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id, new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var result = await world.MarkDisposedHandler().Handle(
            new MarkDisposedCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // CloseReturn.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CloseReturn_FromRestocked_Succeeds_NoEvent()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);
        var outboxBeforeClose = world.Outbox.Written.Count;

        var result = await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(ret.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Return.Closed);
        world.Outbox.Written.Count.Should().Be(outboxBeforeClose);
    }

    [Fact]
    public async Task CloseReturn_FromReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");

        var result = await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CloseReturn_FromUnderInspection_ReturnsValidation()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var result = await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(ret.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CloseReturn_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CloseReturn_Twice_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);
        await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(ret.Id), CancellationToken.None);

        var again = await world.CloseReturnHandler().Handle(
            new CloseReturnCommand(ret.Id), CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // CreateInspection.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateInspection_WhileUnderInspection_Succeeds_EmitsReturnInspected()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var inspector = Guid.NewGuid();

        // SeedInspectedReturnAsync already recorded one inspection; a
        // second decision is allowed (several inspections per return).
        var result = await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(inspector, Inspection.Dispose, "Damaged beyond repair")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(Inspection.Dispose);
        result.Value.Inspector.Should().Be(inspector);
        result.Value.ReturnId.Should().Be(ret.Id);
        var evt = world.Outbox.Written
            .Select(w => w.Payload).OfType<ReturnInspected>().Last();
        evt.ReturnId.Should().Be(ret.Id);
        evt.InspectionId.Should().Be(result.Value.Id);
        evt.Inspector.Should().Be(inspector);
        evt.Result.Should().Be(Inspection.Dispose);
    }

    [Fact]
    public async Task CreateInspection_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(Guid.NewGuid(),
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateInspection_WhileReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);

        var result = await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateInspection_Refurbish_DoesNotMoveReturn()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Refurbish, "Needs repair")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public async Task CreateInspection_AfterOutcome_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        var result = await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Refunds.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateRefund_AfterInspection_Succeeds_StartsPending_NoEvent()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var result = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Upi)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Refund.Pending);
        result.Value.Amount.Should().Be(100m);
        result.Value.Method.Should().Be(Refund.Upi);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ReturnInspected));
    }

    [Fact]
    public async Task CreateRefund_BeforeInspection_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateRefund_WhileReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);

        var result = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateRefund_AmountExceedsReturnedValue_ReturnsValidation()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var result = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(331m, Refund.Cash)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateRefund_CapIsStoredSnapshot_NotCallerDeclared()
    {
        // D-A9: the cap is the ReturnedValue stored on the lines at receipt.
        // This return's line snapshot is 50, so a 100 refund is refused even
        // though the old caller-declared shape would have let the caller
        // declare 330 and pass.
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id, returnedValue: 50m);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);
        await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
            CancellationToken.None);

        var over = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id, new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        var fits = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id, new CreateRefundRequest(50m, Refund.Cash)),
            CancellationToken.None);

        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");
        fits.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateRefund_CumulativeCap_EnforcedAcrossRefunds()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var first = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        // 100 already refunded; a further 250 would exceed 330.
        var over = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(250m, Refund.Cash)),
            CancellationToken.None);
        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");

        // 230 fits exactly: 100 + 230 = 330.
        var fits = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(230m, Refund.Cash)),
            CancellationToken.None);
        fits.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateRefund_FailedRefund_FreesItsAmount_AgainstTheCap()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var first = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(200m, Refund.Cash)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, first.Value!.Id), CancellationToken.None);

        // The failed 200 no longer counts: a fresh 200 fits.
        var again = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(200m, Refund.Cash)),
            CancellationToken.None);
        again.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateRefund_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(Guid.NewGuid(),
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ApproveRefund_FromPending_Succeeds_NoEvent()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        var outboxBefore = world.Outbox.Written.Count;

        var result = await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Refund.Approved);
        world.Outbox.Written.Count.Should().Be(outboxBefore);
    }

    [Fact]
    public async Task ApproveRefund_Twice_ReturnsValidation()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        var again = await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ApproveRefund_RefundOfAnotherReturn_ReturnsNotFound()
    {
        var world = new World();
        var (ret1, _) = await world.SeedInspectedReturnAsync();
        var (ret2, _) = await world.SeedInspectedReturnAsync(number: "RET-1002", key: "key-2");
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret2.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var result = await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret1.Id, refund.Value!.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ProcessRefund_FromApproved_MarksReturnRefunded_EmitsReturnRefunded()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);

        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Upi)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        var result = await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Refund.Processed);
        result.Value.ProcessedAt.Should().NotBeNull();
        ret.Status.Should().Be(Return.Refunded);
        var evt = world.Outbox.Written
            .Select(w => w.Payload).OfType<ReturnRefunded>().Single();
        evt.ReturnId.Should().Be(ret.Id);
        evt.RefundId.Should().Be(refund.Value.Id);
        evt.Amount.Should().Be(100m);
        evt.Method.Should().Be(Refund.Upi);
        evt.StoreId.Should().Be(ret.StoreId!.Value);
        // The final returned lines ride the event so Inventory can
        // disposition the quarantined goods (L10).
        evt.Lines.Should().ContainSingle();
        evt.Lines[0].SkuId.Should().Be(line.SkuId);
        evt.Lines[0].QtyReturned.Should().Be(1m);
        evt.Lines[0].QtyRestocked.Should().Be(1m);
        evt.Lines[0].QtyDisposed.Should().Be(0m);
    }

    [Fact]
    public async Task ProcessRefund_UnaccountedLines_ReturnsValidation_RefundStaysApproved()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id, new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);
        var outboxBefore = world.Outbox.Written.Count;

        var result = await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, refund.Value.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Refunds.Items.Single().Status.Should().Be(Refund.Approved);
        ret.Status.Should().Be(Return.UnderInspection);
        world.Outbox.Written.Count.Should().Be(outboxBefore);
    }

    [Fact]
    public async Task ProcessRefund_FromPending_ReturnsValidation()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var result = await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        refund.Value.Status.Should().Be(Refund.Pending);
        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public async Task ProcessRefund_AfterRestock_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync(qty: 2m);
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 2m, 0m)),
            CancellationToken.None);
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);
        // The refund is approved but outstanding, so the restock outcome
        // is blocked — fail the refund first, then restock.
        await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);
        await world.MarkRestockedHandler().Handle(
            new MarkRestockedCommand(ret.Id), CancellationToken.None);

        // The refund is FAILED now, and the return is RESTOCKED, so
        // processing fails at the return-status check before the domain
        // ever sees the refund.
        var result = await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ProcessRefund_UnknownRefund_ReturnsNotFound()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();

        var result = await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task FailRefund_FromPending_Succeeds()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var result = await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Refund.Failed);
    }

    [Fact]
    public async Task FailRefund_FromApproved_Succeeds()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        var result = await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Refund.Failed);
    }

    [Fact]
    public async Task FailRefund_FromProcessed_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);

        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.ApproveRefundHandler().Handle(
            new ApproveRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);
        await world.ProcessRefundHandler().Handle(
            new ProcessRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        var result = await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund.Value!.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // CreateExchange.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateExchange_AfterInspection_Succeeds_MarksExchanged_EmitsEvent()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);
        var newSkuId = Guid.NewGuid();

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(newSkuId, 1m, 50m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReturnId.Should().Be(ret.Id);
        result.Value.NewSkuId.Should().Be(newSkuId);
        result.Value.Qty.Should().Be(1m);
        result.Value.PriceDifference.Should().Be(50m);
        ret.Status.Should().Be(Return.Exchanged);
        var evt = world.Outbox.Written
            .Select(w => w.Payload).OfType<ReturnExchanged>().Single();
        evt.ReturnId.Should().Be(ret.Id);
        evt.ExchangeId.Should().Be(result.Value.Id);
        evt.NewSkuId.Should().Be(newSkuId);
        evt.Qty.Should().Be(1m);
        evt.PriceDifference.Should().Be(50m);
        evt.StoreId.Should().Be(ret.StoreId!.Value);
        // The final returned lines ride the event so Inventory can
        // disposition the quarantined goods (L9).
        evt.Lines.Should().ContainSingle();
        evt.Lines[0].SkuId.Should().Be(line.SkuId);
        evt.Lines[0].QtyRestocked.Should().Be(1m);
    }

    [Fact]
    public async Task CreateExchange_NegativePriceDifference_Succeeds()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);


        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, -25m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PriceDifference.Should().Be(-25m);
    }

    [Fact]
    public async Task CreateExchange_UnaccountedLines_ReturnsValidation_NoEvent()
    {
        // §7 option (i): exchange is a single outcome, so the disposition
        // must be final first or the goods strand in quarantine.
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var outboxBefore = world.Outbox.Written.Count;

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        ret.Status.Should().Be(Return.UnderInspection);
        world.Exchanges.Items.Should().BeEmpty();
        world.Outbox.Written.Count.Should().Be(outboxBefore);
    }

    [Fact]
    public async Task CreateExchange_BeforeInspection_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        await world.StartInspectionHandler().Handle(
            new StartInspectionCommand(ret.Id), CancellationToken.None);

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateExchange_WithOutstandingRefund_ReturnsValidation()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateExchange_WhileReceived_ReturnsValidation()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateExchange_AfterOutcome_ReturnsValidation()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);

        await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateExchange_UnknownReturn_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(Guid.NewGuid(),
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetReturnById_Found_ReturnsReturn()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");

        var result = await world.GetReturnByIdHandler().Handle(
            new GetReturnByIdQuery(ret.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(ret.Id);
        result.Value.ReturnNumber.Should().Be("RET-1001");
    }

    [Fact]
    public async Task GetReturnById_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetReturnByIdHandler().Handle(
            new GetReturnByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListReturns_FiltersByStatus_SourceType_AndCustomer()
    {
        var world = new World();
        var customerId = Guid.NewGuid();
        var ret1 = world.SeedReturn("RET-1001", customerId: customerId);
        world.SeedReturn("RET-1002", sourceType: Return.SourceOrder);
        var ret3 = world.SeedReturn("RET-1003", customerId: customerId);
        ret3.StartInspection();

        var byStatus = await world.ListReturnsHandler().Handle(
            new ListReturnsQuery(new PaginationParams(1, 20), null, null, null, null,
                Return.UnderInspection),
            CancellationToken.None);
        byStatus.IsSuccess.Should().BeTrue();
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(ret3.Id);

        var bySource = await world.ListReturnsHandler().Handle(
            new ListReturnsQuery(new PaginationParams(1, 20), Return.SourceOrder, null, null, null, null),
            CancellationToken.None);
        bySource.Value!.Total.Should().Be(1);

        var byCustomer = await world.ListReturnsHandler().Handle(
            new ListReturnsQuery(new PaginationParams(1, 20), null, null, null, customerId, null),
            CancellationToken.None);
        byCustomer.Value!.Total.Should().Be(2);
        byCustomer.Value.Items.Select(i => i.Id).Should().Contain(new[] { ret1.Id, ret3.Id });
    }

    [Fact]
    public async Task ListReturns_Pages()
    {
        var world = new World();
        world.SeedReturn("RET-1001");
        world.SeedReturn("RET-1002");
        world.SeedReturn("RET-1003");

        var page1 = await world.ListReturnsHandler().Handle(
            new ListReturnsQuery(new PaginationParams(1, 2), null, null, null, null, null),
            CancellationToken.None);
        page1.Value!.Total.Should().Be(3);
        page1.Value.Items.Should().HaveCount(2);

        var page2 = await world.ListReturnsHandler().Handle(
            new ListReturnsQuery(new PaginationParams(2, 2), null, null, null, null, null),
            CancellationToken.None);
        page2.Value!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task ListReturnLines_ReturnsLinesOfReturn_AndNotFoundForUnknownReturn()
    {
        var world = new World();
        var ret = world.SeedReturn("RET-1001");
        world.SeedReturnLine(ret.Id);
        world.SeedReturnLine(ret.Id);

        var result = await world.ListReturnLinesHandler().Handle(
            new ListReturnLinesQuery(ret.Id, new PaginationParams(1, 20)),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);

        var unknown = await world.ListReturnLinesHandler().Handle(
            new ListReturnLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetInspectionById_Found_AndNotFound()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var inspection = world.Inspections.Items.Single(i => i.ReturnId == ret.Id);

        var found = await world.GetInspectionByIdHandler().Handle(
            new GetInspectionByIdQuery(inspection.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(inspection.Id);

        var unknown = await world.GetInspectionByIdHandler().Handle(
            new GetInspectionByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListInspections_FiltersByResult()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        await world.CreateInspectionHandler().Handle(
            new CreateInspectionCommand(ret.Id,
                new CreateInspectionRequest(Guid.NewGuid(), Inspection.Dispose, null)),
            CancellationToken.None);

        var restock = await world.ListInspectionsHandler().Handle(
            new ListInspectionsQuery(ret.Id, new PaginationParams(1, 20), Inspection.Restock),
            CancellationToken.None);
        restock.Value!.Total.Should().Be(1);
        restock.Value.Items[0].Result.Should().Be(Inspection.Restock);

        var all = await world.ListInspectionsHandler().Handle(
            new ListInspectionsQuery(ret.Id, new PaginationParams(1, 20), null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);

        var unknown = await world.ListInspectionsHandler().Handle(
            new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(1, 20), null),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetRefundById_Found_AndNotFound()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);

        var found = await world.GetRefundByIdHandler().Handle(
            new GetRefundByIdQuery(refund.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Amount.Should().Be(100m);

        var unknown = await world.GetRefundByIdHandler().Handle(
            new GetRefundByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListRefunds_FiltersByStatus()
    {
        var world = new World();
        var (ret, _) = await world.SeedInspectedReturnAsync();
        var refund1 = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(100m, Refund.Cash)),
            CancellationToken.None);
        await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(ret.Id,
                new CreateRefundRequest(50m, Refund.Upi)),
            CancellationToken.None);
        await world.FailRefundHandler().Handle(
            new FailRefundCommand(ret.Id, refund1.Value!.Id), CancellationToken.None);

        var failed = await world.ListRefundsHandler().Handle(
            new ListRefundsQuery(ret.Id, new PaginationParams(1, 20), Refund.Failed),
            CancellationToken.None);
        failed.Value!.Total.Should().Be(1);
        failed.Value.Items[0].Id.Should().Be(refund1.Value.Id);

        var pending = await world.ListRefundsHandler().Handle(
            new ListRefundsQuery(ret.Id, new PaginationParams(1, 20), Refund.Pending),
            CancellationToken.None);
        pending.Value!.Total.Should().Be(1);

        var unknown = await world.ListRefundsHandler().Handle(
            new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(1, 20), null),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetExchangeById_Found_AndNotFound()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);
        var exchange = await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        var found = await world.GetExchangeByIdHandler().Handle(
            new GetExchangeByIdQuery(exchange.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(exchange.Value.Id);

        var unknown = await world.GetExchangeByIdHandler().Handle(
            new GetExchangeByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListExchanges_ReturnsExchangesOfReturn_AndNotFoundForUnknownReturn()
    {
        var world = new World();
        var (ret, line) = await world.SeedInspectedReturnAsync();
        await world.UpdateReturnLineHandler().Handle(
            new UpdateReturnLineCommand(ret.Id, line.Id,
                new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            CancellationToken.None);
        await world.CreateExchangeHandler().Handle(
            new CreateExchangeCommand(ret.Id,
                new CreateExchangeRequest(Guid.NewGuid(), 1m, 0m)),
            CancellationToken.None);

        var result = await world.ListExchangesHandler().Handle(
            new ListExchangesQuery(ret.Id, new PaginationParams(1, 20)),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);

        var unknown = await world.ListExchangesHandler().Handle(
            new ListExchangesQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // World.
    // ------------------------------------------------------------------


    // ---------------- Slice 10 Part B customer linkage ----------------

    [Fact]
    public async Task CreateReturn_CapturesCustomerPhone_EmitsOnReturnReceived()
    {
        var world = new World();
        var customerId = Guid.NewGuid();
        var result = await world.CreateReturnHandler().Handle(
            new CreateReturnCommand(new CreateReturnRequest(
                "RET-PB1", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(),
                customerId, "DAMAGED", Today, "key-pb1",
                new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m,
                    ReturnLine.Good, 330m) }, "9876543210")),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.CustomerId.Should().Be(customerId);
        result.Value.CustomerPhone.Should().Be("9876543210");
        var received = world.Outbox.Written.Select(w => w.Payload)
            .OfType<ReturnReceived>().Single();
        received.CustomerId.Should().Be(customerId);
        received.CustomerPhone.Should().Be("9876543210");
    }

    [Fact]
    public async Task RefundToUdhaarPoints_RequireIdentifiedCustomer()
    {
        var world = new World();
        var (anonymous, _) = await world.SeedInspectedReturnAsync();
        foreach (var method in new[] { Refund.Udhaar, Refund.Points })
        {
            var refused = await world.CreateRefundHandler().Handle(
                new CreateRefundCommand(anonymous.Id,
                    new CreateRefundRequest(100m, method)), CancellationToken.None);
            refused.IsFailure.Should().BeTrue();
            refused.Error!.Message.Should().Contain("identified customer");
        }

        var customerId = Guid.NewGuid();
        var (identified, _) = await world.SeedInspectedReturnAsync(
            number: "RET-PB2", key: "key-pb2", customerId: customerId);
        var ok = await world.CreateRefundHandler().Handle(
            new CreateRefundCommand(identified.Id,
                new CreateRefundRequest(100m, Refund.Udhaar)),
            CancellationToken.None);
        ok.IsSuccess.Should().BeTrue(ok.Error?.Message);
        ok.Value!.Method.Should().Be(Refund.Udhaar);
    }

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeReturnRepository Returns { get; }
        public FakeReturnLineRepository Lines { get; }
        public FakeInspectionRepository Inspections { get; }
        public FakeRefundRepository Refunds { get; }
        public FakeExchangeRepository Exchanges { get; }

        public World()
        {
            Returns = new FakeReturnRepository(Db.Returns);
            Lines = new FakeReturnLineRepository(Db.Lines);
            Inspections = new FakeInspectionRepository(Db.Inspections);
            Refunds = new FakeRefundRepository(Db.Refunds);
            Exchanges = new FakeExchangeRepository(Db.Exchanges);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Returns.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Inspections.Flush);
            Uow.RegisterFlush(Refunds.Flush);
            Uow.RegisterFlush(Exchanges.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateReturnCommandHandler CreateReturnHandler() =>
            new(Returns, Lines, Uow, Outbox, Tenant);
        public AddReturnLineCommandHandler AddReturnLineHandler() =>
            new(Returns, Lines, Uow);
        public RemoveReturnLineCommandHandler RemoveReturnLineHandler() =>
            new(Returns, Lines, Uow);
        public UpdateReturnLineCommandHandler UpdateReturnLineHandler() =>
            new(Returns, Lines, Uow);
        public StartInspectionCommandHandler StartInspectionHandler() =>
            new(Returns, Lines, Uow);
        public MarkRestockedCommandHandler MarkRestockedHandler() =>
            new(Returns, Lines, Inspections, Refunds, Uow, Outbox, Tenant);
        public MarkDisposedCommandHandler MarkDisposedHandler() =>
            new(Returns, Lines, Inspections, Refunds, Uow, Outbox, Tenant);
        public CloseReturnCommandHandler CloseReturnHandler() =>
            new(Returns, Uow);

        public CreateInspectionCommandHandler CreateInspectionHandler() =>
            new(Returns, Inspections, Uow, Outbox, Tenant);

        public CreateRefundCommandHandler CreateRefundHandler() =>
            new(Returns, Lines, Inspections, Refunds, Uow);
        public ApproveRefundCommandHandler ApproveRefundHandler() =>
            new(Returns, Refunds, Uow);
        public ProcessRefundCommandHandler ProcessRefundHandler() =>
            new(Returns, Lines, Refunds, Uow, Outbox, Tenant);
        public FailRefundCommandHandler FailRefundHandler() =>
            new(Returns, Refunds, Uow);

        public CreateExchangeCommandHandler CreateExchangeHandler() =>
            new(Returns, Lines, Inspections, Refunds, Exchanges, Uow, Outbox, Tenant);

        public GetReturnByIdQueryHandler GetReturnByIdHandler() => new(Returns);
        public ListReturnsQueryHandler ListReturnsHandler() => new(Returns);
        public ListReturnLinesQueryHandler ListReturnLinesHandler() => new(Returns, Lines);
        public GetInspectionByIdQueryHandler GetInspectionByIdHandler() => new(Inspections);
        public ListInspectionsQueryHandler ListInspectionsHandler() => new(Returns, Inspections);
        public GetRefundByIdQueryHandler GetRefundByIdHandler() => new(Refunds);
        public ListRefundsQueryHandler ListRefundsHandler() => new(Returns, Refunds);
        public GetExchangeByIdQueryHandler GetExchangeByIdHandler() => new(Exchanges);
        public ListExchangesQueryHandler ListExchangesHandler() => new(Returns, Exchanges);

        // -- seeds ---------------------------------------------------------

        public Return SeedReturn(string number, string sourceType = Return.SourcePosSale,
            Guid? sourceId = null, Guid? storeId = null, Guid? customerId = null,
            string reasonCode = "DAMAGED", string? key = null)
        {
            var ret = Return.Create(number, sourceType, sourceId ?? Guid.NewGuid(),
                storeId ?? Guid.NewGuid(), customerId, reasonCode, Today,
                key ?? "key-" + number).Value!;
            Returns.Seed(ret);
            return ret;
        }

        public ReturnLine SeedReturnLine(Guid returnId, decimal qty = 1m,
            string condition = ReturnLine.Good, Guid? skuId = null,
            decimal returnedValue = 330m)
        {
            // The stored snapshot the refund-cap tests are written against.
            var line = ReturnLine.Create(returnId, skuId ?? Guid.NewGuid(), qty, condition,
                returnedValue).Value!;
            Lines.Seed(line);
            return line;
        }

        public Inspection SeedInspection(Guid returnId, string result = Inspection.Restock,
            Guid? inspector = null, string? remarks = null)
        {
            var inspection = Inspection.Create(returnId, inspector ?? Guid.NewGuid(),
                result, remarks).Value!;
            Inspections.Seed(inspection);
            return inspection;
        }

        public Refund SeedRefund(Guid returnId, decimal amount = 100m,
            string method = Refund.Cash)
        {
            var refund = Refund.Create(returnId, amount, method).Value!;
            Refunds.Seed(refund);
            return refund;
        }

        public Exchange SeedExchange(Guid returnId, Guid? newSkuId = null, decimal qty = 1m,
            decimal priceDifference = 0m)
        {
            var exchange = Exchange.Create(returnId, newSkuId ?? Guid.NewGuid(), qty,
                priceDifference).Value!;
            Exchanges.Seed(exchange);
            return exchange;
        }

        /// <summary>
        /// A return driven through the real handlers to UNDER_INSPECTION with
        /// one RESTOCK (or given) inspection recorded, and one line. The line
        /// is returned so the test can record its inspection outcome.
        /// </summary>
        public async Task<(Return Return, ReturnLine Line)> SeedInspectedReturnAsync(
            decimal qty = 1m, string inspectionResult = Inspection.Restock,
            string number = "RET-1001", string key = "key-1",
            Guid? customerId = null)
        {
            var ret = SeedReturn(number, key: key, customerId: customerId);
            var line = SeedReturnLine(ret.Id, qty);

            var started = await StartInspectionHandler().Handle(
                new StartInspectionCommand(ret.Id), CancellationToken.None);
            if (started.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {started.Error!.Code} — {started.Error.Message}");
            }

            var inspected = await CreateInspectionHandler().Handle(
                new CreateInspectionCommand(ret.Id,
                    new CreateInspectionRequest(Guid.NewGuid(), inspectionResult, null)),
                CancellationToken.None);
            if (inspected.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {inspected.Error!.Code} — {inspected.Error.Message}");
            }

            return (ret, line);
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
    public List<Return> Returns { get; } = new();
    public List<ReturnLine> Lines { get; } = new();
    public List<Inspection> Inspections { get; } = new();
    public List<Refund> Refunds { get; } = new();
    public List<Exchange> Exchanges { get; } = new();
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
/// in-memory repository typed to that aggregate's interface. The handler
/// constructors take the aggregate interfaces, not IRepository&lt;T&gt;.
/// </summary>
internal sealed class FakeReturnRepository : InMemoryRepository<Return>, IReturnRepository
{
    public FakeReturnRepository(List<Return> store) : base(store)
    {
    }
}

internal sealed class FakeReturnLineRepository : InMemoryRepository<ReturnLine>, IReturnLineRepository
{
    public FakeReturnLineRepository(List<ReturnLine> store) : base(store)
    {
    }
}

internal sealed class FakeInspectionRepository : InMemoryRepository<Inspection>, IInspectionRepository
{
    public FakeInspectionRepository(List<Inspection> store) : base(store)
    {
    }
}

internal sealed class FakeRefundRepository : InMemoryRepository<Refund>, IRefundRepository
{
    public FakeRefundRepository(List<Refund> store) : base(store)
    {
    }
}

internal sealed class FakeExchangeRepository : InMemoryRepository<Exchange>, IExchangeRepository
{
    public FakeExchangeRepository(List<Exchange> store) : base(store)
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

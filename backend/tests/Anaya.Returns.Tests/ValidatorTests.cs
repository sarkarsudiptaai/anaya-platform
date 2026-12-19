using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Exchanges;
using Anaya.Returns.Application.Commands.Inspections;
using Anaya.Returns.Application.Commands.Refunds;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Queries.Exchanges;
using Anaya.Returns.Application.Queries.Inspections;
using Anaya.Returns.Application.Queries.Refunds;
using Anaya.Returns.Application.Queries.Returns;
using Anaya.Returns.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Returns.Tests;

/// <summary>
/// One valid + one invalid case per validator (14 commands + 9 queries =
/// 23). Validators mirror the domain invariants and the DDL CHECK values;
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

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static CreateReturnRequest ValidCreateRequest(string number = "RET-1001") =>
        new(number, Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null, "DAMAGED",
            Today, "key-1",
            new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, 330m) });

    // ------------------------------------------------------------------
    // Return commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReturn_Valid_And_Invalid()
    {
        var validator = new CreateReturnCommandValidator();
        Valid(validator, new CreateReturnCommand(ValidCreateRequest()));

        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { ReturnNumber = "" }), "Request.ReturnNumber");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { ReturnNumber = new string('R', 65) }), "Request.ReturnNumber");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { SourceType = "WEB" }), "Request.SourceType");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { SourceId = Guid.Empty }), "Request.SourceId");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { StoreId = Guid.Empty }), "Request.StoreId");
        // Required at receipt since 2026-12-19: missing store is refused too.
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { StoreId = null }), "Request.StoreId");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { CustomerId = Guid.Empty }), "Request.CustomerId");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { ReasonCode = "" }), "Request.ReasonCode");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { ReasonCode = new string('R', 65) }), "Request.ReasonCode");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { ReturnDate = default }), "Request.ReturnDate");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { IdempotencyKey = "" }), "Request.IdempotencyKey");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { IdempotencyKey = new string('K', 129) }), "Request.IdempotencyKey");
        Invalid(validator, new CreateReturnCommand(ValidCreateRequest() with
            { Lines = Array.Empty<AddReturnLineRequest>() }), "Request.Lines");
        Invalid(validator, new CreateReturnCommand(new CreateReturnRequest(
            "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
            "DAMAGED", Today,
            "key-1", new[] { new AddReturnLineRequest(Guid.Empty, 1m, ReturnLine.Good) })),
            "Request.Lines[0].SkuId");
        Invalid(validator, new CreateReturnCommand(new CreateReturnRequest(
            "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
            "DAMAGED", Today,
            "key-1", new[] { new AddReturnLineRequest(Guid.NewGuid(), 0m, ReturnLine.Good) })),
            "Request.Lines[0].QtyReturned");
        Invalid(validator, new CreateReturnCommand(new CreateReturnRequest(
            "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
            "DAMAGED", Today,
            "key-1", new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, "USED") })),
            "Request.Lines[0].Condition");
        Invalid(validator, new CreateReturnCommand(new CreateReturnRequest(
            "RET-1001", Return.SourcePosSale, Guid.NewGuid(), Guid.NewGuid(), null,
            "DAMAGED", Today,
            "key-1", new[] { new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, -1m) })),
            "Request.Lines[0].ReturnedValue");
    }

    [Fact]
    public void AddReturnLine_Valid_And_Invalid()
    {
        var validator = new AddReturnLineCommandValidator();
        Valid(validator, new AddReturnLineCommand(Guid.NewGuid(),
            new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good)));

        Invalid(validator, new AddReturnLineCommand(Guid.Empty,
            new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good)),
            "ReturnId");
        Invalid(validator, new AddReturnLineCommand(Guid.NewGuid(),
            new AddReturnLineRequest(Guid.Empty, 1m, ReturnLine.Good)),
            "Request.SkuId");
        Invalid(validator, new AddReturnLineCommand(Guid.NewGuid(),
            new AddReturnLineRequest(Guid.NewGuid(), 0m, ReturnLine.Good)),
            "Request.QtyReturned");
        Invalid(validator, new AddReturnLineCommand(Guid.NewGuid(),
            new AddReturnLineRequest(Guid.NewGuid(), 1m, "USED")),
            "Request.Condition");
        Invalid(validator, new AddReturnLineCommand(Guid.NewGuid(),
            new AddReturnLineRequest(Guid.NewGuid(), 1m, ReturnLine.Good, -1m)),
            "Request.ReturnedValue");
    }

    [Fact]
    public void RemoveReturnLine_Valid_And_Invalid()
    {
        var validator = new RemoveReturnLineCommandValidator();
        Valid(validator, new RemoveReturnLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveReturnLineCommand(Guid.Empty, Guid.NewGuid()),
            "ReturnId");
        Invalid(validator, new RemoveReturnLineCommand(Guid.NewGuid(), Guid.Empty),
            "ReturnLineId");
    }

    [Fact]
    public void UpdateReturnLine_Valid_And_Invalid()
    {
        var validator = new UpdateReturnLineCommandValidator();
        Valid(validator, new UpdateReturnLineCommand(Guid.NewGuid(), Guid.NewGuid(),
            new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)));

        Invalid(validator, new UpdateReturnLineCommand(Guid.Empty, Guid.NewGuid(),
            new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            "ReturnId");
        Invalid(validator, new UpdateReturnLineCommand(Guid.NewGuid(), Guid.Empty,
            new UpdateReturnLineRequest(ReturnLine.Good, 1m, 0m)),
            "ReturnLineId");
        Invalid(validator, new UpdateReturnLineCommand(Guid.NewGuid(), Guid.NewGuid(),
            new UpdateReturnLineRequest("USED", 1m, 0m)),
            "Request.Condition");
        Invalid(validator, new UpdateReturnLineCommand(Guid.NewGuid(), Guid.NewGuid(),
            new UpdateReturnLineRequest(ReturnLine.Good, -1m, 0m)),
            "Request.QtyRestocked");
        Invalid(validator, new UpdateReturnLineCommand(Guid.NewGuid(), Guid.NewGuid(),
            new UpdateReturnLineRequest(ReturnLine.Good, 1m, -1m)),
            "Request.QtyDisposed");
    }

    [Fact]
    public void StartInspection_Valid_And_Invalid()
    {
        var validator = new StartInspectionCommandValidator();
        Valid(validator, new StartInspectionCommand(Guid.NewGuid()));

        Invalid(validator, new StartInspectionCommand(Guid.Empty), "ReturnId");
    }

    [Fact]
    public void MarkRestocked_Valid_And_Invalid()
    {
        var validator = new MarkRestockedCommandValidator();
        Valid(validator, new MarkRestockedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkRestockedCommand(Guid.Empty), "ReturnId");
    }

    [Fact]
    public void MarkDisposed_Valid_And_Invalid()
    {
        var validator = new MarkDisposedCommandValidator();
        Valid(validator, new MarkDisposedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkDisposedCommand(Guid.Empty), "ReturnId");
    }

    [Fact]
    public void CloseReturn_Valid_And_Invalid()
    {
        var validator = new CloseReturnCommandValidator();
        Valid(validator, new CloseReturnCommand(Guid.NewGuid()));

        Invalid(validator, new CloseReturnCommand(Guid.Empty), "ReturnId");
    }

    // ------------------------------------------------------------------
    // Inspection commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateInspection_Valid_And_Invalid()
    {
        var validator = new CreateInspectionCommandValidator();
        Valid(validator, new CreateInspectionCommand(Guid.NewGuid(),
            new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)));

        Invalid(validator, new CreateInspectionCommand(Guid.Empty,
            new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock, null)),
            "ReturnId");
        Invalid(validator, new CreateInspectionCommand(Guid.NewGuid(),
            new CreateInspectionRequest(Guid.Empty, Inspection.Restock, null)),
            "Request.Inspector");
        Invalid(validator, new CreateInspectionCommand(Guid.NewGuid(),
            new CreateInspectionRequest(Guid.NewGuid(), "REPAIR", null)),
            "Request.Result");
        Invalid(validator, new CreateInspectionCommand(Guid.NewGuid(),
            new CreateInspectionRequest(Guid.NewGuid(), Inspection.Restock,
                new string('R', 1001))),
            "Request.Remarks");
    }

    // ------------------------------------------------------------------
    // Refund commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateRefund_Valid_And_Invalid()
    {
        var validator = new CreateRefundCommandValidator();
        Valid(validator, new CreateRefundCommand(Guid.NewGuid(),
            new CreateRefundRequest(100m, Refund.Cash)));

        Invalid(validator, new CreateRefundCommand(Guid.Empty,
            new CreateRefundRequest(100m, Refund.Cash)),
            "ReturnId");
        Invalid(validator, new CreateRefundCommand(Guid.NewGuid(),
            new CreateRefundRequest(0m, Refund.Cash)),
            "Request.Amount");
        Invalid(validator, new CreateRefundCommand(Guid.NewGuid(),
            new CreateRefundRequest(100m, "CHEQUE")),
            "Request.Method");
        // No caller-declared ReturnedValue any more (D-A9): the cap is the
        // snapshot stored on the return lines, enforced in the handler, so
        // the amount's ceiling is not a validator concern.
    }

    [Fact]
    public void ApproveRefund_Valid_And_Invalid()
    {
        var validator = new ApproveRefundCommandValidator();
        Valid(validator, new ApproveRefundCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ApproveRefundCommand(Guid.Empty, Guid.NewGuid()),
            "ReturnId");
        Invalid(validator, new ApproveRefundCommand(Guid.NewGuid(), Guid.Empty),
            "RefundId");
    }

    [Fact]
    public void ProcessRefund_Valid_And_Invalid()
    {
        var validator = new ProcessRefundCommandValidator();
        Valid(validator, new ProcessRefundCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ProcessRefundCommand(Guid.Empty, Guid.NewGuid()),
            "ReturnId");
        Invalid(validator, new ProcessRefundCommand(Guid.NewGuid(), Guid.Empty),
            "RefundId");
    }

    [Fact]
    public void FailRefund_Valid_And_Invalid()
    {
        var validator = new FailRefundCommandValidator();
        Valid(validator, new FailRefundCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new FailRefundCommand(Guid.Empty, Guid.NewGuid()),
            "ReturnId");
        Invalid(validator, new FailRefundCommand(Guid.NewGuid(), Guid.Empty),
            "RefundId");
    }

    // ------------------------------------------------------------------
    // Exchange commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateExchange_Valid_And_Invalid()
    {
        var validator = new CreateExchangeCommandValidator();
        Valid(validator, new CreateExchangeCommand(Guid.NewGuid(),
            new CreateExchangeRequest(Guid.NewGuid(), 1m, 50m)));

        Invalid(validator, new CreateExchangeCommand(Guid.Empty,
            new CreateExchangeRequest(Guid.NewGuid(), 1m, 50m)),
            "ReturnId");
        Invalid(validator, new CreateExchangeCommand(Guid.NewGuid(),
            new CreateExchangeRequest(Guid.Empty, 1m, 50m)),
            "Request.NewSkuId");
        Invalid(validator, new CreateExchangeCommand(Guid.NewGuid(),
            new CreateExchangeRequest(Guid.NewGuid(), 0m, 50m)),
            "Request.Qty");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetReturnById_Valid_And_Invalid()
    {
        var validator = new GetReturnByIdQueryValidator();
        Valid(validator, new GetReturnByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReturnByIdQuery(Guid.Empty), "ReturnId");
    }

    [Fact]
    public void ListReturns_Valid_And_Invalid()
    {
        var validator = new ListReturnsQueryValidator();
        Valid(validator, new ListReturnsQuery(new PaginationParams(1, 20), null, null, null, null, null));
        Valid(validator, new ListReturnsQuery(new PaginationParams(1, 20), Return.SourceOrder,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Return.Restocked));

        Invalid(validator, new ListReturnsQuery(new PaginationParams(0, 20), null, null, null, null, null),
            "Paging.Page");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 101), null, null, null, null, null),
            "Paging.PageSize");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 20), "WEB", null, null, null, null),
            "SourceType");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 20), null, Guid.Empty, null, null, null),
            "SourceId");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 20), null, null, Guid.Empty, null, null),
            "StoreId");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 20), null, null, null, Guid.Empty, null),
            "CustomerId");
        Invalid(validator, new ListReturnsQuery(new PaginationParams(1, 20), null, null, null, null, "SHIPPED"),
            "Status");
    }

    [Fact]
    public void ListReturnLines_Valid_And_Invalid()
    {
        var validator = new ListReturnLinesQueryValidator();
        Valid(validator, new ListReturnLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListReturnLinesQuery(Guid.Empty, new PaginationParams(1, 20)),
            "ReturnId");
        Invalid(validator, new ListReturnLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20)),
            "Paging.Page");
        Invalid(validator, new ListReturnLinesQuery(Guid.NewGuid(), new PaginationParams(1, 101)),
            "Paging.PageSize");
    }

    [Fact]
    public void GetInspectionById_Valid_And_Invalid()
    {
        var validator = new GetInspectionByIdQueryValidator();
        Valid(validator, new GetInspectionByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetInspectionByIdQuery(Guid.Empty), "InspectionId");
    }

    [Fact]
    public void ListInspections_Valid_And_Invalid()
    {
        var validator = new ListInspectionsQueryValidator();
        Valid(validator, new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(1, 20), null));
        Valid(validator, new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(1, 20), Inspection.Dispose));

        Invalid(validator, new ListInspectionsQuery(Guid.Empty, new PaginationParams(1, 20), null),
            "ReturnId");
        Invalid(validator, new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(0, 20), null),
            "Paging.Page");
        Invalid(validator, new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(1, 101), null),
            "Paging.PageSize");
        Invalid(validator, new ListInspectionsQuery(Guid.NewGuid(), new PaginationParams(1, 20), "REPAIR"),
            "Result");
    }

    [Fact]
    public void GetRefundById_Valid_And_Invalid()
    {
        var validator = new GetRefundByIdQueryValidator();
        Valid(validator, new GetRefundByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetRefundByIdQuery(Guid.Empty), "RefundId");
    }

    [Fact]
    public void ListRefunds_Valid_And_Invalid()
    {
        var validator = new ListRefundsQueryValidator();
        Valid(validator, new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(1, 20), null));
        Valid(validator, new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(1, 20), Refund.Processed));

        Invalid(validator, new ListRefundsQuery(Guid.Empty, new PaginationParams(1, 20), null),
            "ReturnId");
        Invalid(validator, new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(0, 20), null),
            "Paging.Page");
        Invalid(validator, new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(1, 101), null),
            "Paging.PageSize");
        Invalid(validator, new ListRefundsQuery(Guid.NewGuid(), new PaginationParams(1, 20), "PAID"),
            "Status");
    }

    [Fact]
    public void GetExchangeById_Valid_And_Invalid()
    {
        var validator = new GetExchangeByIdQueryValidator();
        Valid(validator, new GetExchangeByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetExchangeByIdQuery(Guid.Empty), "ExchangeId");
    }

    [Fact]
    public void ListExchanges_Valid_And_Invalid()
    {
        var validator = new ListExchangesQueryValidator();
        Valid(validator, new ListExchangesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListExchangesQuery(Guid.Empty, new PaginationParams(1, 20)),
            "ReturnId");
        Invalid(validator, new ListExchangesQuery(Guid.NewGuid(), new PaginationParams(0, 20)),
            "Paging.Page");
        Invalid(validator, new ListExchangesQuery(Guid.NewGuid(), new PaginationParams(1, 101)),
            "Paging.PageSize");
    }
}

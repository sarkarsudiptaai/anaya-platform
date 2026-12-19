using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Adjustments;
using Anaya.Inventory.Application.Commands.Allocations;
using Anaya.Inventory.Application.Commands.Batches;
using Anaya.Inventory.Application.Commands.CycleCounts;
using Anaya.Inventory.Application.Commands.ReasonCodes;
using Anaya.Inventory.Application.Commands.Reservations;
using Anaya.Inventory.Application.Commands.Stock;
using Anaya.Inventory.Application.Queries.Adjustments;
using Anaya.Inventory.Application.Queries.Allocations;
using Anaya.Inventory.Application.Queries.Balances;
using Anaya.Inventory.Application.Queries.Batches;
using Anaya.Inventory.Application.Queries.CycleCounts;
using Anaya.Inventory.Application.Queries.Ledger;
using Anaya.Inventory.Application.Queries.ReasonCodes;
using Anaya.Inventory.Application.Queries.Reservations;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>
/// One valid + one invalid case per validator (27 commands + 18 queries =
/// 45; ExpireReservationsCommand deliberately has no validator class —
/// the sweep takes no input, so there is nothing to validate).
/// Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    // ------------------------------------------------------------------
    // Batch commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateBatch_Valid_And_Invalid()
    {
        var validator = new CreateBatchCommandValidator();
        Valid(validator, new CreateBatchCommand(new CreateBatchRequest(Guid.NewGuid(), "B-001", null, null)));

        Invalid(validator,
            new CreateBatchCommand(new CreateBatchRequest(Guid.Empty, "B-001", null, null)),
            "Request.SkuId");
        Invalid(validator,
            new CreateBatchCommand(new CreateBatchRequest(Guid.NewGuid(), "", null, null)),
            "Request.BatchCode");
        Invalid(validator,
            new CreateBatchCommand(new CreateBatchRequest(Guid.NewGuid(), "B-001",
                new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 1))),
            "Request.ExpiryDate");
    }

    [Fact]
    public void UpdateBatchStatus_Valid_And_Invalid()
    {
        var validator = new UpdateBatchStatusCommandValidator();
        Valid(validator, new UpdateBatchStatusCommand(Guid.NewGuid(),
            new UpdateBatchStatusRequest(Batch.Expired)));

        Invalid(validator,
            new UpdateBatchStatusCommand(Guid.Empty, new UpdateBatchStatusRequest(Batch.Expired)),
            "BatchId");
        Invalid(validator,
            new UpdateBatchStatusCommand(Guid.NewGuid(), new UpdateBatchStatusRequest(Batch.Active)),
            "Request.Status");
    }

    [Fact]
    public void DeleteBatch_Valid_And_Invalid()
    {
        var validator = new DeleteBatchCommandValidator();
        Valid(validator, new DeleteBatchCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteBatchCommand(Guid.Empty), "BatchId");
    }

    // ------------------------------------------------------------------
    // Reservation commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReservation_Valid_And_Invalid()
    {
        var validator = new CreateReservationCommandValidator();
        Valid(validator, new CreateReservationCommand(new CreateReservationRequest(
            Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos, Guid.NewGuid(), 5m,
            DateTimeOffset.UtcNow.AddHours(1))));

        Invalid(validator,
            new CreateReservationCommand(new CreateReservationRequest(
                Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos, Guid.NewGuid(), 0m, null)),
            "Request.Qty");
        Invalid(validator,
            new CreateReservationCommand(new CreateReservationRequest(
                Guid.NewGuid(), Guid.NewGuid(), "WEB", Guid.NewGuid(), 1m, null)),
            "Request.SourceType");
        Invalid(validator,
            new CreateReservationCommand(new CreateReservationRequest(
                Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos, Guid.NewGuid(), 1m,
                DateTimeOffset.UtcNow.AddHours(-1))),
            "Request.ExpiresAt");
    }

    [Fact]
    public void ReleaseReservation_Valid_And_Invalid()
    {
        var validator = new ReleaseReservationCommandValidator();
        Valid(validator, new ReleaseReservationCommand(Guid.NewGuid()));

        Invalid(validator, new ReleaseReservationCommand(Guid.Empty), "ReservationId");
    }

    [Fact]
    public void ConsumeReservation_Valid_And_Invalid()
    {
        var validator = new ConsumeReservationCommandValidator();
        Valid(validator, new ConsumeReservationCommand(Guid.NewGuid()));
        Valid(validator, new ConsumeReservationCommand(Guid.NewGuid(), 4m));
        Invalid(validator, new ConsumeReservationCommand(Guid.NewGuid(), 0m), "Qty");

        Invalid(validator, new ConsumeReservationCommand(Guid.Empty), "ReservationId");
    }

    // ------------------------------------------------------------------
    // Allocation commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateAllocation_Valid_And_Invalid()
    {
        var validator = new CreateAllocationCommandValidator();
        Valid(validator, new CreateAllocationCommand(new CreateAllocationRequest(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, 4m, null)));
        // A null ToStoreId is a channel earmark, not an error.
        Valid(validator, new CreateAllocationCommand(new CreateAllocationRequest(
            Guid.NewGuid(), Guid.NewGuid(), null, "B2B", 4m, null)));

        var fromStore = Guid.NewGuid();
        Invalid(validator,
            new CreateAllocationCommand(new CreateAllocationRequest(
                Guid.NewGuid(), fromStore, Guid.NewGuid(), null, 0m, null)),
            "Request.Qty");
        Invalid(validator,
            new CreateAllocationCommand(new CreateAllocationRequest(
                Guid.NewGuid(), fromStore, fromStore, null, 1m, null)),
            "Request");
    }

    [Fact]
    public void ApproveAllocation_Valid_And_Invalid()
    {
        var validator = new ApproveAllocationCommandValidator();
        Valid(validator, new ApproveAllocationCommand(Guid.NewGuid()));

        Invalid(validator, new ApproveAllocationCommand(Guid.Empty), "AllocationId");
    }

    [Fact]
    public void CompleteAllocation_Valid_And_Invalid()
    {
        var validator = new CompleteAllocationCommandValidator();
        Valid(validator, new CompleteAllocationCommand(Guid.NewGuid()));

        Invalid(validator, new CompleteAllocationCommand(Guid.Empty), "AllocationId");
    }

    [Fact]
    public void CancelAllocation_Valid_And_Invalid()
    {
        var validator = new CancelAllocationCommandValidator();
        Valid(validator, new CancelAllocationCommand(Guid.NewGuid()));

        Invalid(validator, new CancelAllocationCommand(Guid.Empty), "AllocationId");
    }

    // ------------------------------------------------------------------
    // Adjustment commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateAdjustment_Valid_And_Invalid()
    {
        var validator = new CreateAdjustmentCommandValidator();
        Valid(validator, new CreateAdjustmentCommand(new CreateAdjustmentRequest(
            Guid.NewGuid(), Guid.NewGuid(), -2m, "RC-ADJ-01")));

        Invalid(validator,
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(
                Guid.NewGuid(), Guid.NewGuid(), 0m, "RC-ADJ-01")),
            "Request.QtyDelta");
        Invalid(validator,
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(
                Guid.NewGuid(), Guid.NewGuid(), 1m, "")),
            "Request.ReasonCode");
    }

    [Fact]
    public void SubmitAdjustmentForApproval_Valid_And_Invalid()
    {
        var validator = new SubmitAdjustmentForApprovalCommandValidator();
        Valid(validator, new SubmitAdjustmentForApprovalCommand(Guid.NewGuid()));

        Invalid(validator, new SubmitAdjustmentForApprovalCommand(Guid.Empty), "AdjustmentId");
    }

    [Fact]
    public void ApproveAdjustment_Valid_And_Invalid()
    {
        var validator = new ApproveAdjustmentCommandValidator();
        Valid(validator, new ApproveAdjustmentCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator,
            new ApproveAdjustmentCommand(Guid.Empty, Guid.NewGuid()), "AdjustmentId");
        Invalid(validator,
            new ApproveAdjustmentCommand(Guid.NewGuid(), Guid.Empty), "ApprovedBy");
    }

    [Fact]
    public void RejectAdjustment_Valid_And_Invalid()
    {
        var validator = new RejectAdjustmentCommandValidator();
        Valid(validator, new RejectAdjustmentCommand(Guid.NewGuid()));

        Invalid(validator, new RejectAdjustmentCommand(Guid.Empty), "AdjustmentId");
    }

    [Fact]
    public void PostAdjustment_Valid_And_Invalid()
    {
        var validator = new PostAdjustmentCommandValidator();
        Valid(validator, new PostAdjustmentCommand(Guid.NewGuid()));

        Invalid(validator, new PostAdjustmentCommand(Guid.Empty), "AdjustmentId");
    }

    // ------------------------------------------------------------------
    // Cycle-count commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateCycleCount_Valid_And_Invalid()
    {
        var validator = new CreateCycleCountCommandValidator();
        Valid(validator, new CreateCycleCountCommand(
            new CreateCycleCountRequest(Guid.NewGuid(), Today, null)));

        Invalid(validator,
            new CreateCycleCountCommand(new CreateCycleCountRequest(Guid.Empty, Today, null)),
            "Request.StoreId");
    }

    [Fact]
    public void StartCycleCount_Valid_And_Invalid()
    {
        var validator = new StartCycleCountCommandValidator();
        Valid(validator, new StartCycleCountCommand(Guid.NewGuid()));

        Invalid(validator, new StartCycleCountCommand(Guid.Empty), "CycleCountId");
    }

    [Fact]
    public void AddCycleCountLine_Valid_And_Invalid()
    {
        var validator = new AddCycleCountLineCommandValidator();
        Valid(validator, new AddCycleCountLineCommand(Guid.NewGuid(),
            new AddCycleCountLineRequest(Guid.NewGuid(), 10m, 9m)));

        Invalid(validator,
            new AddCycleCountLineCommand(Guid.NewGuid(),
                new AddCycleCountLineRequest(Guid.NewGuid(), -1m, 0m)),
            "Request.SystemQty");
        Invalid(validator,
            new AddCycleCountLineCommand(Guid.Empty,
                new AddCycleCountLineRequest(Guid.NewGuid(), 10m, 10m)),
            "CycleCountId");
    }

    [Fact]
    public void CompleteCycleCount_Valid_And_Invalid()
    {
        var validator = new CompleteCycleCountCommandValidator();
        Valid(validator, new CompleteCycleCountCommand(Guid.NewGuid()));

        Invalid(validator, new CompleteCycleCountCommand(Guid.Empty), "CycleCountId");
    }

    [Fact]
    public void PostCycleCount_Valid_And_Invalid()
    {
        var validator = new PostCycleCountCommandValidator();
        Valid(validator, new PostCycleCountCommand(Guid.NewGuid()));

        Invalid(validator, new PostCycleCountCommand(Guid.Empty), "CycleCountId");
    }

    // ------------------------------------------------------------------
    // Reason-code commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReasonCode_Valid_And_Invalid()
    {
        var validator = new CreateReasonCodeCommandValidator();
        Valid(validator, new CreateReasonCodeCommand(
            new CreateReasonCodeRequest("RC-001", ReasonCode.Adjustment, null)));

        Invalid(validator,
            new CreateReasonCodeCommand(new CreateReasonCodeRequest("", ReasonCode.Adjustment, null)),
            "Request.Code");
        Invalid(validator,
            new CreateReasonCodeCommand(new CreateReasonCodeRequest("RC-001", "OTHER", null)),
            "Request.Category");
    }

    [Fact]
    public void UpdateReasonCode_Valid_And_Invalid()
    {
        var validator = new UpdateReasonCodeCommandValidator();
        Valid(validator, new UpdateReasonCodeCommand(Guid.NewGuid(),
            new UpdateReasonCodeRequest("new description")));

        Invalid(validator,
            new UpdateReasonCodeCommand(Guid.Empty, new UpdateReasonCodeRequest("x")),
            "ReasonCodeId");
    }

    [Fact]
    public void DeleteReasonCode_Valid_And_Invalid()
    {
        var validator = new DeleteReasonCodeCommandValidator();
        Valid(validator, new DeleteReasonCodeCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteReasonCodeCommand(Guid.Empty), "ReasonCodeId");
    }

    // ------------------------------------------------------------------
    // Stock commands.
    // ------------------------------------------------------------------

    [Fact]
    public void TransferStock_Valid_And_Invalid()
    {
        var validator = new TransferStockCommandValidator();
        Valid(validator, new TransferStockCommand(new TransferStockRequest(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, null, null)));

        var store = Guid.NewGuid();
        Invalid(validator,
            new TransferStockCommand(new TransferStockRequest(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m, null, null)),
            "Request.Qty");
        Invalid(validator,
            new TransferStockCommand(new TransferStockRequest(
                store, store, Guid.NewGuid(), 1m, null, null)),
            "Request");
    }

    [Fact]
    public void QuarantineStock_Valid_And_Invalid()
    {
        var validator = new QuarantineStockCommandValidator();
        Valid(validator, new QuarantineStockCommand(new QuarantineStockRequest(
            Guid.NewGuid(), Guid.NewGuid(), 2m, null, null)));

        Invalid(validator,
            new QuarantineStockCommand(new QuarantineStockRequest(
                Guid.NewGuid(), Guid.NewGuid(), 0m, null, null)),
            "Request.Qty");
    }

    [Fact]
    public void ReleaseQuarantine_Valid_And_Invalid()
    {
        var validator = new ReleaseQuarantineCommandValidator();
        Valid(validator, new ReleaseQuarantineCommand(new ReleaseQuarantineRequest(
            Guid.NewGuid(), Guid.NewGuid(), 1m)));

        Invalid(validator,
            new ReleaseQuarantineCommand(new ReleaseQuarantineRequest(
                Guid.NewGuid(), Guid.NewGuid(), 0m)),
            "Request.Qty");
    }

    [Fact]
    public void DisposeQuarantinedStock_Valid_And_Invalid()
    {
        var validator = new DisposeQuarantinedStockCommandValidator();
        Valid(validator, new DisposeQuarantinedStockCommand(new DisposeQuarantinedStockRequest(
            Guid.NewGuid(), Guid.NewGuid(), 1m, "RC-DMG-01")));

        Invalid(validator,
            new DisposeQuarantinedStockCommand(new DisposeQuarantinedStockRequest(
                Guid.NewGuid(), Guid.NewGuid(), 1m, "")),
            "Request.ReasonCode");
    }

    // ------------------------------------------------------------------
    // Batch queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetBatchById_Valid_And_Invalid()
    {
        var validator = new GetBatchByIdQueryValidator();
        Valid(validator, new GetBatchByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetBatchByIdQuery(Guid.Empty), "BatchId");
    }

    [Fact]
    public void ListBatches_Valid_And_Invalid()
    {
        var validator = new ListBatchesQueryValidator();
        Valid(validator, new ListBatchesQuery(new PaginationParams(1, 20), null, null));

        Invalid(validator,
            new ListBatchesQuery(new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator,
            new ListBatchesQuery(new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator,
            new ListBatchesQuery(new PaginationParams(1, 20), null, "NOPE"), "Status");
    }

    // ------------------------------------------------------------------
    // Ledger queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetLedgerEntryById_Valid_And_Invalid()
    {
        var validator = new GetLedgerEntryByIdQueryValidator();
        Valid(validator, new GetLedgerEntryByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetLedgerEntryByIdQuery(Guid.Empty), "LedgerId");
    }

    [Fact]
    public void ListLedgerEntries_Valid_And_Invalid()
    {
        var validator = new ListLedgerEntriesQueryValidator();
        Valid(validator, new ListLedgerEntriesQuery(
            new PaginationParams(1, 20), null, null, null, null, null));

        Invalid(validator,
            new ListLedgerEntriesQuery(new PaginationParams(0, 20), null, null, null, null, null),
            "Paging.Page");
        Invalid(validator,
            new ListLedgerEntriesQuery(
                new PaginationParams(1, 20), null, null, null, null, "NOPE"),
            "MovementType");
    }

    // ------------------------------------------------------------------
    // Balance queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetStockBalance_Valid_And_Invalid()
    {
        var validator = new GetStockBalanceQueryValidator();
        Valid(validator, new GetStockBalanceQuery(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new GetStockBalanceQuery(Guid.Empty, Guid.NewGuid()), "SkuId");
    }

    [Fact]
    public void GetAvailableToPromise_Valid_And_Invalid()
    {
        var validator = new GetAvailableToPromiseQueryValidator();
        Valid(validator, new GetAvailableToPromiseQuery(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new GetAvailableToPromiseQuery(Guid.NewGuid(), Guid.Empty), "StoreId");
    }

    [Fact]
    public void ListStockBalances_Valid_And_Invalid()
    {
        var validator = new ListStockBalancesQueryValidator();
        Valid(validator, new ListStockBalancesQuery(new PaginationParams(1, 20), null, null));

        Invalid(validator,
            new ListStockBalancesQuery(new PaginationParams(1, 0), null, null), "Paging.PageSize");
    }

    // ------------------------------------------------------------------
    // Reservation queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetReservationById_Valid_And_Invalid()
    {
        var validator = new GetReservationByIdQueryValidator();
        Valid(validator, new GetReservationByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReservationByIdQuery(Guid.Empty), "ReservationId");
    }

    [Fact]
    public void ListReservations_Valid_And_Invalid()
    {
        var validator = new ListReservationsQueryValidator();
        Valid(validator, new ListReservationsQuery(
            new PaginationParams(1, 20), null, null, null, null));

        Invalid(validator,
            new ListReservationsQuery(new PaginationParams(1, 20), null, null, "WEB", null),
            "SourceType");
        Invalid(validator,
            new ListReservationsQuery(new PaginationParams(1, 20), null, null, null, "NOPE"),
            "Status");
    }

    // ------------------------------------------------------------------
    // Allocation queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAllocationById_Valid_And_Invalid()
    {
        var validator = new GetAllocationByIdQueryValidator();
        Valid(validator, new GetAllocationByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetAllocationByIdQuery(Guid.Empty), "AllocationId");
    }

    [Fact]
    public void ListAllocations_Valid_And_Invalid()
    {
        var validator = new ListAllocationsQueryValidator();
        Valid(validator, new ListAllocationsQuery(
            new PaginationParams(1, 20), null, null, null, null));

        Invalid(validator,
            new ListAllocationsQuery(new PaginationParams(1, 20), null, null, null, "NOPE"),
            "Status");
    }

    // ------------------------------------------------------------------
    // Adjustment queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAdjustmentById_Valid_And_Invalid()
    {
        var validator = new GetAdjustmentByIdQueryValidator();
        Valid(validator, new GetAdjustmentByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetAdjustmentByIdQuery(Guid.Empty), "AdjustmentId");
    }

    [Fact]
    public void ListAdjustments_Valid_And_Invalid()
    {
        var validator = new ListAdjustmentsQueryValidator();
        Valid(validator, new ListAdjustmentsQuery(
            new PaginationParams(1, 20), null, null, null));

        Invalid(validator,
            new ListAdjustmentsQuery(new PaginationParams(1, 20), null, null, "NOPE"),
            "Status");
    }

    // ------------------------------------------------------------------
    // Cycle-count queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetCycleCountById_Valid_And_Invalid()
    {
        var validator = new GetCycleCountByIdQueryValidator();
        Valid(validator, new GetCycleCountByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetCycleCountByIdQuery(Guid.Empty), "CycleCountId");
    }

    [Fact]
    public void ListCycleCounts_Valid_And_Invalid()
    {
        var validator = new ListCycleCountsQueryValidator();
        Valid(validator, new ListCycleCountsQuery(new PaginationParams(1, 20), null, null));

        Invalid(validator,
            new ListCycleCountsQuery(new PaginationParams(1, 20), null, "NOPE"), "Status");
    }

    [Fact]
    public void ListCycleCountLines_Valid_And_Invalid()
    {
        var validator = new ListCycleCountLinesQueryValidator();
        Valid(validator, new ListCycleCountLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20), null));

        Invalid(validator,
            new ListCycleCountLinesQuery(Guid.Empty, new PaginationParams(1, 20), null),
            "CycleCountId");
        Invalid(validator,
            new ListCycleCountLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20), null),
            "Paging.Page");
    }

    // ------------------------------------------------------------------
    // Reason-code queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetReasonCodeById_Valid_And_Invalid()
    {
        var validator = new GetReasonCodeByIdQueryValidator();
        Valid(validator, new GetReasonCodeByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReasonCodeByIdQuery(Guid.Empty), "ReasonCodeId");
    }

    [Fact]
    public void ListReasonCodes_Valid_And_Invalid()
    {
        var validator = new ListReasonCodesQueryValidator();
        Valid(validator, new ListReasonCodesQuery(new PaginationParams(1, 20), null));

        Invalid(validator,
            new ListReasonCodesQuery(new PaginationParams(1, 20), "NOPE"), "Category");
    }
}

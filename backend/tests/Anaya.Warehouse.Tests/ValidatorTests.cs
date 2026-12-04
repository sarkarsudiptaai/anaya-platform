using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Commands.Putaways;
using Anaya.Warehouse.Application.Commands.StockTransfers;
using Anaya.Warehouse.Application.Commands.StorageLocations;
using Anaya.Warehouse.Application.Commands.Warehouses;
using Anaya.Warehouse.Application.Queries.Picks;
using Anaya.Warehouse.Application.Queries.Putaways;
using Anaya.Warehouse.Application.Queries.StockTransfers;
using Anaya.Warehouse.Application.Queries.StorageLocations;
using Anaya.Warehouse.Application.Queries.Warehouses;
using Anaya.Warehouse.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// One valid + one invalid case per validator (23 commands + 13 queries =
/// 36). Validators mirror the domain invariants and the DDL CHECK values;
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
    // Warehouse commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateWarehouse_Valid_And_Invalid()
    {
        var validator = new CreateWarehouseCommandValidator();
        Valid(validator, new CreateWarehouseCommand(
            new CreateWarehouseRequest("WH-001", "Main", null, null)));

        Invalid(validator, new CreateWarehouseCommand(
            new CreateWarehouseRequest("", "Main", null, null)),
            "Request.Code");
        Invalid(validator, new CreateWarehouseCommand(
            new CreateWarehouseRequest(new string('W', 65), "Main", null, null)),
            "Request.Code");
        Invalid(validator, new CreateWarehouseCommand(
            new CreateWarehouseRequest("WH-001", "", null, null)),
            "Request.Name");
        Invalid(validator, new CreateWarehouseCommand(
            new CreateWarehouseRequest("WH-001", "Main", Guid.Empty, null)),
            "Request.StoreId");
    }

    [Fact]
    public void UpdateWarehouse_Valid_And_Invalid()
    {
        var validator = new UpdateWarehouseCommandValidator();
        Valid(validator, new UpdateWarehouseCommand(Guid.NewGuid(),
            new UpdateWarehouseRequest("Renamed", null, null)));

        Invalid(validator, new UpdateWarehouseCommand(Guid.Empty,
            new UpdateWarehouseRequest("Renamed", null, null)),
            "WarehouseId");
        Invalid(validator, new UpdateWarehouseCommand(Guid.NewGuid(),
            new UpdateWarehouseRequest("", null, null)),
            "Request.Name");
        Invalid(validator, new UpdateWarehouseCommand(Guid.NewGuid(),
            new UpdateWarehouseRequest("Renamed", Guid.Empty, null)),
            "Request.StoreId");
    }

    [Fact]
    public void DeleteWarehouse_Valid_And_Invalid()
    {
        var validator = new DeleteWarehouseCommandValidator();
        Valid(validator, new DeleteWarehouseCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteWarehouseCommand(Guid.Empty), "WarehouseId");
    }

    // ------------------------------------------------------------------
    // Storage-location commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateStorageLocation_Valid_And_Invalid()
    {
        var validator = new CreateStorageLocationCommandValidator();
        Valid(validator, new CreateStorageLocationCommand(
            new CreateStorageLocationRequest(Guid.NewGuid(), "A-01", "Zone A", 100m)));

        Invalid(validator, new CreateStorageLocationCommand(
            new CreateStorageLocationRequest(Guid.Empty, "A-01", null, null)),
            "Request.WarehouseId");
        Invalid(validator, new CreateStorageLocationCommand(
            new CreateStorageLocationRequest(Guid.NewGuid(), "", null, null)),
            "Request.Code");
        Invalid(validator, new CreateStorageLocationCommand(
            new CreateStorageLocationRequest(Guid.NewGuid(), "A-01", null, 0m)),
            "Request.Capacity");
    }

    [Fact]
    public void UpdateStorageLocation_Valid_And_Invalid()
    {
        var validator = new UpdateStorageLocationCommandValidator();
        Valid(validator, new UpdateStorageLocationCommand(Guid.NewGuid(),
            new UpdateStorageLocationRequest("Zone B", 50m)));

        Invalid(validator, new UpdateStorageLocationCommand(Guid.Empty,
            new UpdateStorageLocationRequest(null, null)),
            "StorageLocationId");
        Invalid(validator, new UpdateStorageLocationCommand(Guid.NewGuid(),
            new UpdateStorageLocationRequest(null, -1m)),
            "Request.Capacity");
    }

    [Fact]
    public void DeleteStorageLocation_Valid_And_Invalid()
    {
        var validator = new DeleteStorageLocationCommandValidator();
        Valid(validator, new DeleteStorageLocationCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteStorageLocationCommand(Guid.Empty), "StorageLocationId");
    }

    // ------------------------------------------------------------------
    // Putaway commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreatePutaway_Valid_And_Invalid()
    {
        var validator = new CreatePutawayCommandValidator();
        Valid(validator, new CreatePutawayCommand(
            new CreatePutawayRequest(Guid.NewGuid(), Guid.NewGuid(), Today)));

        Invalid(validator, new CreatePutawayCommand(
            new CreatePutawayRequest(Guid.Empty, Guid.NewGuid(), null)),
            "Request.GrnId");
        Invalid(validator, new CreatePutawayCommand(
            new CreatePutawayRequest(Guid.NewGuid(), Guid.Empty, null)),
            "Request.WarehouseId");
    }

    [Fact]
    public void StartPutaway_Valid_And_Invalid()
    {
        var validator = new StartPutawayCommandValidator();
        Valid(validator, new StartPutawayCommand(Guid.NewGuid()));

        Invalid(validator, new StartPutawayCommand(Guid.Empty), "PutawayId");
    }

    [Fact]
    public void AddPutawayLine_Valid_And_Invalid()
    {
        var validator = new AddPutawayLineCommandValidator();
        Valid(validator, new AddPutawayLineCommand(Guid.NewGuid(),
            new AddPutawayLineRequest(Guid.NewGuid(), Guid.NewGuid(), 5m)));

        Invalid(validator, new AddPutawayLineCommand(Guid.Empty,
            new AddPutawayLineRequest(Guid.NewGuid(), Guid.NewGuid(), 5m)),
            "PutawayId");
        Invalid(validator, new AddPutawayLineCommand(Guid.NewGuid(),
            new AddPutawayLineRequest(Guid.Empty, Guid.NewGuid(), 5m)),
            "Request.SkuId");
        Invalid(validator, new AddPutawayLineCommand(Guid.NewGuid(),
            new AddPutawayLineRequest(Guid.NewGuid(), Guid.Empty, 5m)),
            "Request.LocationId");
        Invalid(validator, new AddPutawayLineCommand(Guid.NewGuid(),
            new AddPutawayLineRequest(Guid.NewGuid(), Guid.NewGuid(), 0m)),
            "Request.Qty");
    }

    [Fact]
    public void RemovePutawayLine_Valid_And_Invalid()
    {
        var validator = new RemovePutawayLineCommandValidator();
        Valid(validator, new RemovePutawayLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemovePutawayLineCommand(Guid.Empty, Guid.NewGuid()), "PutawayId");
        Invalid(validator, new RemovePutawayLineCommand(Guid.NewGuid(), Guid.Empty), "PutawayLineId");
    }

    [Fact]
    public void CompletePutaway_Valid_And_Invalid()
    {
        var validator = new CompletePutawayCommandValidator();
        Valid(validator, new CompletePutawayCommand(Guid.NewGuid()));

        Invalid(validator, new CompletePutawayCommand(Guid.Empty), "PutawayId");
    }

    // ------------------------------------------------------------------
    // Pick commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreatePick_Valid_And_Invalid()
    {
        var validator = new CreatePickCommandValidator();
        Valid(validator, new CreatePickCommand(
            new CreatePickRequest(Guid.NewGuid(), Guid.NewGuid(), null)));

        Invalid(validator, new CreatePickCommand(
            new CreatePickRequest(Guid.Empty, Guid.NewGuid(), null)),
            "Request.OrderId");
        Invalid(validator, new CreatePickCommand(
            new CreatePickRequest(Guid.NewGuid(), Guid.Empty, null)),
            "Request.WarehouseId");
        Invalid(validator, new CreatePickCommand(
            new CreatePickRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty)),
            "Request.Picker");
    }

    [Fact]
    public void StartPick_Valid_And_Invalid()
    {
        var validator = new StartPickCommandValidator();
        Valid(validator, new StartPickCommand(Guid.NewGuid()));

        Invalid(validator, new StartPickCommand(Guid.Empty), "PickId");
    }

    [Fact]
    public void AddPickLine_Valid_And_Invalid()
    {
        var validator = new AddPickLineCommandValidator();
        Valid(validator, new AddPickLineCommand(Guid.NewGuid(),
            new AddPickLineRequest(Guid.NewGuid(), Guid.NewGuid(), 2m)));

        Invalid(validator, new AddPickLineCommand(Guid.Empty,
            new AddPickLineRequest(Guid.NewGuid(), Guid.NewGuid(), 2m)),
            "PickId");
        Invalid(validator, new AddPickLineCommand(Guid.NewGuid(),
            new AddPickLineRequest(Guid.Empty, Guid.NewGuid(), 2m)),
            "Request.SkuId");
        Invalid(validator, new AddPickLineCommand(Guid.NewGuid(),
            new AddPickLineRequest(Guid.NewGuid(), Guid.Empty, 2m)),
            "Request.LocationId");
        Invalid(validator, new AddPickLineCommand(Guid.NewGuid(),
            new AddPickLineRequest(Guid.NewGuid(), Guid.NewGuid(), 0m)),
            "Request.QtyPicked");
    }

    [Fact]
    public void RemovePickLine_Valid_And_Invalid()
    {
        var validator = new RemovePickLineCommandValidator();
        Valid(validator, new RemovePickLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemovePickLineCommand(Guid.Empty, Guid.NewGuid()), "PickId");
        Invalid(validator, new RemovePickLineCommand(Guid.NewGuid(), Guid.Empty), "PickLineId");
    }

    [Fact]
    public void CompletePick_Valid_And_Invalid()
    {
        var validator = new CompletePickCommandValidator();
        Valid(validator, new CompletePickCommand(Guid.NewGuid()));

        Invalid(validator, new CompletePickCommand(Guid.Empty), "PickId");
    }

    [Fact]
    public void CancelPick_Valid_And_Invalid()
    {
        var validator = new CancelPickCommandValidator();
        Valid(validator, new CancelPickCommand(Guid.NewGuid()));

        Invalid(validator, new CancelPickCommand(Guid.Empty), "PickId");
    }

    // ------------------------------------------------------------------
    // Stock-transfer commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateStockTransfer_Valid_And_Invalid()
    {
        var validator = new CreateStockTransferCommandValidator();
        Valid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "TRF-1001", Guid.NewGuid(), Guid.NewGuid(), null)));

        Invalid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "", Guid.NewGuid(), Guid.NewGuid(), null)),
            "Request.TransferNumber");
        Invalid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "TRF-1001", Guid.Empty, Guid.NewGuid(), null)),
            "Request.FromStoreId");
        Invalid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "TRF-1001", Guid.NewGuid(), Guid.Empty, null)),
            "Request.ToStoreId");
        var sameStore = Guid.NewGuid();
        Invalid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "TRF-1001", sameStore, sameStore, null)),
            "Request");
        Invalid(validator, new CreateStockTransferCommand(new CreateStockTransferRequest(
            "TRF-1001", Guid.NewGuid(), Guid.NewGuid(), new string('K', 101))),
            "Request.IdempotencyKey");
    }

    [Fact]
    public void AddStockTransferLine_Valid_And_Invalid()
    {
        var validator = new AddStockTransferLineCommandValidator();
        Valid(validator, new AddStockTransferLineCommand(Guid.NewGuid(),
            new AddStockTransferLineRequest(Guid.NewGuid(), 5m)));

        Invalid(validator, new AddStockTransferLineCommand(Guid.Empty,
            new AddStockTransferLineRequest(Guid.NewGuid(), 5m)),
            "TransferId");
        Invalid(validator, new AddStockTransferLineCommand(Guid.NewGuid(),
            new AddStockTransferLineRequest(Guid.Empty, 5m)),
            "Request.SkuId");
        Invalid(validator, new AddStockTransferLineCommand(Guid.NewGuid(),
            new AddStockTransferLineRequest(Guid.NewGuid(), 0m)),
            "Request.Qty");
    }

    [Fact]
    public void RemoveStockTransferLine_Valid_And_Invalid()
    {
        var validator = new RemoveStockTransferLineCommandValidator();
        Valid(validator, new RemoveStockTransferLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveStockTransferLineCommand(Guid.Empty, Guid.NewGuid()), "TransferId");
        Invalid(validator, new RemoveStockTransferLineCommand(Guid.NewGuid(), Guid.Empty), "TransferLineId");
    }

    [Fact]
    public void DispatchStockTransfer_Valid_And_Invalid()
    {
        var validator = new DispatchStockTransferCommandValidator();
        Valid(validator, new DispatchStockTransferCommand(Guid.NewGuid()));

        Invalid(validator, new DispatchStockTransferCommand(Guid.Empty), "TransferId");
    }

    [Fact]
    public void ReceiveStockTransfer_Valid_And_Invalid()
    {
        var validator = new ReceiveStockTransferCommandValidator();
        Valid(validator, new ReceiveStockTransferCommand(Guid.NewGuid(),
            new ReceiveStockTransferRequest(new[]
            {
                new ReceiveStockTransferLineRequest(Guid.NewGuid(), 5m),
            })));

        Invalid(validator, new ReceiveStockTransferCommand(Guid.Empty,
            new ReceiveStockTransferRequest(new[]
            {
                new ReceiveStockTransferLineRequest(Guid.NewGuid(), 5m),
            })),
            "TransferId");
        Invalid(validator, new ReceiveStockTransferCommand(Guid.NewGuid(),
            new ReceiveStockTransferRequest(Array.Empty<ReceiveStockTransferLineRequest>())),
            "Request.Lines");
        Invalid(validator, new ReceiveStockTransferCommand(Guid.NewGuid(),
            new ReceiveStockTransferRequest(new[]
            {
                new ReceiveStockTransferLineRequest(Guid.Empty, 5m),
            })),
            "Request.Lines[0].TransferLineId");
        Invalid(validator, new ReceiveStockTransferCommand(Guid.NewGuid(),
            new ReceiveStockTransferRequest(new[]
            {
                new ReceiveStockTransferLineRequest(Guid.NewGuid(), -1m),
            })),
            "Request.Lines[0].QtyReceived");
    }

    [Fact]
    public void CancelStockTransfer_Valid_And_Invalid()
    {
        var validator = new CancelStockTransferCommandValidator();
        Valid(validator, new CancelStockTransferCommand(Guid.NewGuid()));

        Invalid(validator, new CancelStockTransferCommand(Guid.Empty), "TransferId");
    }

    // ------------------------------------------------------------------
    // Warehouse queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetWarehouseById_Valid_And_Invalid()
    {
        var validator = new GetWarehouseByIdQueryValidator();
        Valid(validator, new GetWarehouseByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetWarehouseByIdQuery(Guid.Empty), "WarehouseId");
    }

    [Fact]
    public void ListWarehouses_Valid_And_Invalid()
    {
        var validator = new ListWarehousesQueryValidator();
        Valid(validator, new ListWarehousesQuery(new PaginationParams(1, 20), Guid.NewGuid()));

        Invalid(validator, new ListWarehousesQuery(new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListWarehousesQuery(new PaginationParams(1, 0), null), "Paging.PageSize");
        Invalid(validator, new ListWarehousesQuery(new PaginationParams(1, 101), null), "Paging.PageSize");
        Invalid(validator, new ListWarehousesQuery(new PaginationParams(1, 20), Guid.Empty), "StoreId");
    }

    // ------------------------------------------------------------------
    // Storage-location queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetStorageLocationById_Valid_And_Invalid()
    {
        var validator = new GetStorageLocationByIdQueryValidator();
        Valid(validator, new GetStorageLocationByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetStorageLocationByIdQuery(Guid.Empty), "StorageLocationId");
    }

    [Fact]
    public void ListStorageLocations_Valid_And_Invalid()
    {
        var validator = new ListStorageLocationsQueryValidator();
        Valid(validator, new ListStorageLocationsQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), "Zone A"));

        Invalid(validator, new ListStorageLocationsQuery(
            new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListStorageLocationsQuery(
            new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator, new ListStorageLocationsQuery(
            new PaginationParams(1, 20), Guid.Empty, null), "WarehouseId");
    }

    // ------------------------------------------------------------------
    // Putaway queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetPutawayById_Valid_And_Invalid()
    {
        var validator = new GetPutawayByIdQueryValidator();
        Valid(validator, new GetPutawayByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetPutawayByIdQuery(Guid.Empty), "PutawayId");
    }

    [Fact]
    public void ListPutaways_Valid_And_Invalid()
    {
        var validator = new ListPutawaysQueryValidator();
        Valid(validator, new ListPutawaysQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), Putaway.InProgress, Guid.NewGuid()));

        Invalid(validator, new ListPutawaysQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListPutawaysQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListPutawaysQuery(
            new PaginationParams(1, 20), Guid.Empty, null, null), "WarehouseId");
        Invalid(validator, new ListPutawaysQuery(
            new PaginationParams(1, 20), null, "CANCELLED", null), "Status");
        Invalid(validator, new ListPutawaysQuery(
            new PaginationParams(1, 20), null, null, Guid.Empty), "GrnId");
    }

    [Fact]
    public void ListPutawayLines_Valid_And_Invalid()
    {
        var validator = new ListPutawayLinesQueryValidator();
        Valid(validator, new ListPutawayLinesQuery(new PaginationParams(1, 20), Guid.NewGuid()));

        Invalid(validator, new ListPutawayLinesQuery(new PaginationParams(0, 20), Guid.NewGuid()), "Paging.Page");
        Invalid(validator, new ListPutawayLinesQuery(new PaginationParams(1, 20), Guid.Empty), "PutawayId");
    }

    // ------------------------------------------------------------------
    // Pick queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetPickById_Valid_And_Invalid()
    {
        var validator = new GetPickByIdQueryValidator();
        Valid(validator, new GetPickByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetPickByIdQuery(Guid.Empty), "PickId");
    }

    [Fact]
    public void ListPicks_Valid_And_Invalid()
    {
        var validator = new ListPicksQueryValidator();
        Valid(validator, new ListPicksQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), Pick.Completed, Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ListPicksQuery(
            new PaginationParams(0, 20), null, null, null, null), "Paging.Page");
        Invalid(validator, new ListPicksQuery(
            new PaginationParams(1, 101), null, null, null, null), "Paging.PageSize");
        Invalid(validator, new ListPicksQuery(
            new PaginationParams(1, 20), Guid.Empty, null, null, null), "WarehouseId");
        Invalid(validator, new ListPicksQuery(
            new PaginationParams(1, 20), null, "SHIPPED", null, null), "Status");
        Invalid(validator, new ListPicksQuery(
            new PaginationParams(1, 20), null, null, Guid.Empty, null), "OrderId");
        Invalid(validator, new ListPicksQuery(
            new PaginationParams(1, 20), null, null, null, Guid.Empty), "Picker");
    }

    [Fact]
    public void ListPickLines_Valid_And_Invalid()
    {
        var validator = new ListPickLinesQueryValidator();
        Valid(validator, new ListPickLinesQuery(new PaginationParams(1, 20), Guid.NewGuid()));

        Invalid(validator, new ListPickLinesQuery(new PaginationParams(0, 20), Guid.NewGuid()), "Paging.Page");
        Invalid(validator, new ListPickLinesQuery(new PaginationParams(1, 20), Guid.Empty), "PickId");
    }

    // ------------------------------------------------------------------
    // Stock-transfer queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetStockTransferById_Valid_And_Invalid()
    {
        var validator = new GetStockTransferByIdQueryValidator();
        Valid(validator, new GetStockTransferByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetStockTransferByIdQuery(Guid.Empty), "TransferId");
    }

    [Fact]
    public void ListStockTransfers_Valid_And_Invalid()
    {
        var validator = new ListStockTransfersQueryValidator();
        Valid(validator, new ListStockTransfersQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), Guid.NewGuid(), StockTransfer.InTransit));

        Invalid(validator, new ListStockTransfersQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListStockTransfersQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListStockTransfersQuery(
            new PaginationParams(1, 20), Guid.Empty, null, null), "FromStoreId");
        Invalid(validator, new ListStockTransfersQuery(
            new PaginationParams(1, 20), null, Guid.Empty, null), "ToStoreId");
        Invalid(validator, new ListStockTransfersQuery(
            new PaginationParams(1, 20), null, null, "PENDING"), "Status");
    }

    [Fact]
    public void ListStockTransferLines_Valid_And_Invalid()
    {
        var validator = new ListStockTransferLinesQueryValidator();
        Valid(validator, new ListStockTransferLinesQuery(new PaginationParams(1, 20), Guid.NewGuid()));

        Invalid(validator, new ListStockTransferLinesQuery(new PaginationParams(0, 20), Guid.NewGuid()), "Paging.Page");
        Invalid(validator, new ListStockTransferLinesQuery(new PaginationParams(1, 20), Guid.Empty), "TransferId");
    }
}

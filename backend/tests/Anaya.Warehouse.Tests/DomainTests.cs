using Anaya.Warehouse.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// Domain tests for the Warehouse service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), and
/// the lifecycle transitions (putaway DRAFT → IN_PROGRESS → COMPLETED, pick
/// DRAFT → IN_PROGRESS → COMPLETED / CANCELLED, transfer DRAFT → IN_TRANSIT
/// → RECEIVED / CANCELLED from DRAFT only, and the short-receipt rule).
/// No database needed. Warehouse owns locations and the physical work, not
/// stock quantities — there is no ATP or balance math here to prove.
/// </summary>
public sealed class DomainTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var warehouseId = Guid.NewGuid();

        var warehouse1 = Domain.Warehouse.Create("WH-001", "Main", null, null).Value!;
        var warehouse2 = Domain.Warehouse.Create("WH-002", "Second", null, null).Value!;
        warehouse1.Id.Should().NotBe(Guid.Empty);
        warehouse1.Id.Should().NotBe(warehouse2.Id);

        var location1 = StorageLocation.Create(warehouseId, "A-01", "A", 100m).Value!;
        var location2 = StorageLocation.Create(warehouseId, "A-02", "A", 100m).Value!;
        location1.Id.Should().NotBe(Guid.Empty);
        location1.Id.Should().NotBe(location2.Id);

        var putaway1 = Putaway.Create(Guid.NewGuid(), warehouseId, Today).Value!;
        var putaway2 = Putaway.Create(Guid.NewGuid(), warehouseId, Today).Value!;
        putaway1.Id.Should().NotBe(Guid.Empty);
        putaway1.Id.Should().NotBe(putaway2.Id);

        var line1 = PutawayLine.Create(putaway1.Id, Guid.NewGuid(), location1.Id, 5m).Value!;
        var line2 = PutawayLine.Create(putaway1.Id, Guid.NewGuid(), location1.Id, 5m).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var pick1 = Pick.Create(Guid.NewGuid(), warehouseId, null).Value!;
        var pick2 = Pick.Create(Guid.NewGuid(), warehouseId, null).Value!;
        pick1.Id.Should().NotBe(Guid.Empty);
        pick1.Id.Should().NotBe(pick2.Id);

        var pickLine1 = PickLine.Create(pick1.Id, Guid.NewGuid(), location1.Id, 2m).Value!;
        var pickLine2 = PickLine.Create(pick1.Id, Guid.NewGuid(), location1.Id, 2m).Value!;
        pickLine1.Id.Should().NotBe(Guid.Empty);
        pickLine1.Id.Should().NotBe(pickLine2.Id);

        var transfer1 = StockTransfer.Create("TRF-1", Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        var transfer2 = StockTransfer.Create("TRF-2", Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        transfer1.Id.Should().NotBe(Guid.Empty);
        transfer1.Id.Should().NotBe(transfer2.Id);

        var transferLine1 = StockTransferLine.Create(transfer1.Id, Guid.NewGuid(), 3m).Value!;
        var transferLine2 = StockTransferLine.Create(transfer1.Id, Guid.NewGuid(), 3m).Value!;
        transferLine1.Id.Should().NotBe(Guid.Empty);
        transferLine1.Id.Should().NotBe(transferLine2.Id);
    }

    // ------------------------------------------------------------------
    // Warehouse.
    // ------------------------------------------------------------------

    [Fact]
    public void Warehouse_Create_Valid_TrimsCodeAndName()
    {
        var warehouse = Domain.Warehouse.Create("  WH-001  ", "  Main Warehouse  ", Guid.NewGuid(), "  1 Main Road  ").Value!;

        warehouse.Code.Should().Be("WH-001");
        warehouse.Name.Should().Be("Main Warehouse");
        warehouse.Address.Should().Be("1 Main Road");
        warehouse.StoreId.Should().NotBeNull();
    }

    [Fact]
    public void Warehouse_Create_CentralWarehouse_HasNoStoreId()
    {
        var warehouse = Domain.Warehouse.Create("WH-CENTRAL", "Central", null, null).Value!;

        warehouse.StoreId.Should().BeNull();
    }

    [Fact]
    public void Warehouse_Create_EmptyCode_Fails()
    {
        var result = Domain.Warehouse.Create("", "Main", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Warehouse_Create_EmptyName_Fails()
    {
        var result = Domain.Warehouse.Create("WH-001", "  ", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Warehouse_Create_EmptyStoreId_Fails()
    {
        var result = Domain.Warehouse.Create("WH-001", "Main", Guid.Empty, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Warehouse_Update_ChangesDescriptiveFields_ButNotCode()
    {
        var warehouse = Domain.Warehouse.Create("WH-001", "Main", null, null).Value!;
        var storeId = Guid.NewGuid();

        var updated = warehouse.Update("Renamed", storeId, "2 Other Road");

        updated.IsSuccess.Should().BeTrue();
        warehouse.Code.Should().Be("WH-001");
        warehouse.Name.Should().Be("Renamed");
        warehouse.StoreId.Should().Be(storeId);
        warehouse.Address.Should().Be("2 Other Road");
    }

    [Fact]
    public void Warehouse_Update_EmptyName_Fails()
    {
        var warehouse = Domain.Warehouse.Create("WH-001", "Main", null, null).Value!;

        warehouse.Update("", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Warehouse_Update_EmptyStoreId_Fails()
    {
        var warehouse = Domain.Warehouse.Create("WH-001", "Main", null, null).Value!;

        warehouse.Update("Main", Guid.Empty, null).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // StorageLocation.
    // ------------------------------------------------------------------

    [Fact]
    public void StorageLocation_Create_Valid()
    {
        var location = StorageLocation.Create(Guid.NewGuid(), "A-01", "Zone A", 100m).Value!;

        location.Code.Should().Be("A-01");
        location.Zone.Should().Be("Zone A");
        location.Capacity.Should().Be(100m);
    }

    [Fact]
    public void StorageLocation_Create_EmptyWarehouseId_Fails()
    {
        StorageLocation.Create(Guid.Empty, "A-01", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StorageLocation_Create_EmptyCode_Fails()
    {
        StorageLocation.Create(Guid.NewGuid(), " ", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StorageLocation_Create_ZeroOrNegativeCapacity_Fails()
    {
        StorageLocation.Create(Guid.NewGuid(), "A-01", null, 0m).IsFailure.Should().BeTrue();
        StorageLocation.Create(Guid.NewGuid(), "A-01", null, -5m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StorageLocation_Update_Valid_And_ZeroCapacity_Fails()
    {
        var location = StorageLocation.Create(Guid.NewGuid(), "A-01", "Zone A", 100m).Value!;

        location.Update("Zone B", 50m).IsSuccess.Should().BeTrue();
        location.Zone.Should().Be("Zone B");
        location.Capacity.Should().Be(50m);

        location.Update(null, 0m).IsFailure.Should().BeTrue();
        location.Capacity.Should().Be(50m);
    }

    // ------------------------------------------------------------------
    // Putaway.
    // ------------------------------------------------------------------

    [Fact]
    public void Putaway_Create_Valid_StartsDraft()
    {
        var putaway = Putaway.Create(Guid.NewGuid(), Guid.NewGuid(), Today).Value!;

        putaway.Status.Should().Be(Putaway.Draft);
        putaway.PutawayDate.Should().Be(Today);
    }

    [Fact]
    public void Putaway_Create_EmptyGrnId_Fails()
    {
        Putaway.Create(Guid.Empty, Guid.NewGuid(), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Putaway_Create_EmptyWarehouseId_Fails()
    {
        Putaway.Create(Guid.NewGuid(), Guid.Empty, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Putaway_Start_DraftToInProgress_ThenStartAgain_Fails()
    {
        var putaway = Putaway.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        putaway.Start().IsSuccess.Should().BeTrue();
        putaway.Status.Should().Be(Putaway.InProgress);

        putaway.Start().IsFailure.Should().BeTrue();
        putaway.Status.Should().Be(Putaway.InProgress);
    }

    [Fact]
    public void Putaway_Complete_FromDraft_Fails_FromInProgress_Succeeds()
    {
        var putaway = Putaway.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        putaway.Complete().IsFailure.Should().BeTrue();
        putaway.Status.Should().Be(Putaway.Draft);

        putaway.Start();
        putaway.Complete().IsSuccess.Should().BeTrue();
        putaway.Status.Should().Be(Putaway.Completed);
    }

    [Fact]
    public void Putaway_Start_AfterComplete_Fails()
    {
        var putaway = Putaway.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        putaway.Start();
        putaway.Complete();

        putaway.Start().IsFailure.Should().BeTrue();
        putaway.Status.Should().Be(Putaway.Completed);
    }

    // ------------------------------------------------------------------
    // PutawayLine.
    // ------------------------------------------------------------------

    [Fact]
    public void PutawayLine_Create_Valid()
    {
        var line = PutawayLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m).Value!;

        line.Qty.Should().Be(5m);
    }

    [Fact]
    public void PutawayLine_Create_EmptyIds_Fail()
    {
        PutawayLine.Create(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 5m).IsFailure.Should().BeTrue();
        PutawayLine.Create(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), 5m).IsFailure.Should().BeTrue();
        PutawayLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 5m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void PutawayLine_Create_ZeroOrNegativeQty_Fails()
    {
        PutawayLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m).IsFailure.Should().BeTrue();
        PutawayLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), -1m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Pick.
    // ------------------------------------------------------------------

    [Fact]
    public void Pick_Create_Valid_StartsDraft()
    {
        var pick = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()).Value!;

        pick.Status.Should().Be(Pick.Draft);
        pick.Picker.Should().NotBeNull();
    }

    [Fact]
    public void Pick_Create_EmptyOrderId_Fails()
    {
        Pick.Create(Guid.Empty, Guid.NewGuid(), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Pick_Create_EmptyWarehouseId_Fails()
    {
        Pick.Create(Guid.NewGuid(), Guid.Empty, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Pick_Create_EmptyPicker_Fails()
    {
        Pick.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Pick_Start_DraftToInProgress_ThenStartAgain_Fails()
    {
        var pick = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        pick.Start().IsSuccess.Should().BeTrue();
        pick.Status.Should().Be(Pick.InProgress);

        pick.Start().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Pick_Complete_FromDraft_Fails_FromInProgress_Succeeds()
    {
        var pick = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        pick.Complete().IsFailure.Should().BeTrue();

        pick.Start();
        pick.Complete().IsSuccess.Should().BeTrue();
        pick.Status.Should().Be(Pick.Completed);
    }

    [Fact]
    public void Pick_Cancel_FromDraft_And_FromInProgress_Succeeds()
    {
        var fromDraft = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        fromDraft.Cancel().IsSuccess.Should().BeTrue();
        fromDraft.Status.Should().Be(Pick.Cancelled);

        var fromProgress = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        fromProgress.Start();
        fromProgress.Cancel().IsSuccess.Should().BeTrue();
        fromProgress.Status.Should().Be(Pick.Cancelled);
    }

    [Fact]
    public void Pick_Cancel_FromCompleted_Fails_StartAfterCancel_Fails()
    {
        var pick = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        pick.Start();
        pick.Complete();

        pick.Cancel().IsFailure.Should().BeTrue();
        pick.Status.Should().Be(Pick.Completed);

        var cancelled = Pick.Create(Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        cancelled.Cancel();
        cancelled.Start().IsFailure.Should().BeTrue();
        cancelled.Status.Should().Be(Pick.Cancelled);
    }

    // ------------------------------------------------------------------
    // PickLine.
    // ------------------------------------------------------------------

    [Fact]
    public void PickLine_Create_Valid()
    {
        var line = PickLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m).Value!;

        line.QtyPicked.Should().Be(2m);
    }

    [Fact]
    public void PickLine_Create_EmptyIds_Fail()
    {
        PickLine.Create(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 2m).IsFailure.Should().BeTrue();
        PickLine.Create(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), 2m).IsFailure.Should().BeTrue();
        PickLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 2m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void PickLine_Create_ZeroOrNegativeQtyPicked_Fails()
    {
        PickLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m).IsFailure.Should().BeTrue();
        PickLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), -1m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // StockTransfer.
    // ------------------------------------------------------------------

    [Fact]
    public void StockTransfer_Create_Valid_StartsDraft_WithZeroReceived()
    {
        var transfer = StockTransfer.Create("TRF-1001", Guid.NewGuid(), Guid.NewGuid(), "key-1").Value!;

        transfer.Status.Should().Be(StockTransfer.Draft);
        transfer.TransferNumber.Should().Be("TRF-1001");
        transfer.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void StockTransfer_Create_EmptyTransferNumber_Fails()
    {
        StockTransfer.Create("  ", Guid.NewGuid(), Guid.NewGuid(), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransfer_Create_EmptyStores_Fail()
    {
        StockTransfer.Create("TRF-1", Guid.Empty, Guid.NewGuid(), null).IsFailure.Should().BeTrue();
        StockTransfer.Create("TRF-1", Guid.NewGuid(), Guid.Empty, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransfer_Create_SameStore_Fails()
    {
        var storeId = Guid.NewGuid();

        StockTransfer.Create("TRF-1", storeId, storeId, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransfer_Dispatch_DraftToInTransit_ThenDispatchAgain_Fails()
    {
        var transfer = StockTransfer.Create("TRF-1", Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        transfer.Dispatch().IsSuccess.Should().BeTrue();
        transfer.Status.Should().Be(StockTransfer.InTransit);

        transfer.Dispatch().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransfer_Receive_FromDraft_Fails_FromInTransit_Succeeds()
    {
        var transfer = StockTransfer.Create("TRF-1", Guid.NewGuid(), Guid.NewGuid(), null).Value!;

        transfer.Receive().IsFailure.Should().BeTrue();
        transfer.Status.Should().Be(StockTransfer.Draft);

        transfer.Dispatch();
        transfer.Receive().IsSuccess.Should().BeTrue();
        transfer.Status.Should().Be(StockTransfer.Received);
    }

    [Fact]
    public void StockTransfer_Cancel_FromDraft_Succeeds_FromInTransit_And_Received_Fails()
    {
        var fromDraft = StockTransfer.Create("TRF-1", Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        fromDraft.Cancel().IsSuccess.Should().BeTrue();
        fromDraft.Status.Should().Be(StockTransfer.Cancelled);

        var inTransit = StockTransfer.Create("TRF-2", Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        inTransit.Dispatch();
        inTransit.Cancel().IsFailure.Should().BeTrue();
        inTransit.Status.Should().Be(StockTransfer.InTransit);

        var received = StockTransfer.Create("TRF-3", Guid.NewGuid(), Guid.NewGuid(), null).Value!;
        received.Dispatch();
        received.Receive();
        received.Cancel().IsFailure.Should().BeTrue();
        received.Status.Should().Be(StockTransfer.Received);
    }

    // ------------------------------------------------------------------
    // StockTransferLine.
    // ------------------------------------------------------------------

    [Fact]
    public void StockTransferLine_Create_Valid_QtyReceivedStartsAtZero()
    {
        var line = StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m).Value!;

        line.Qty.Should().Be(5m);
        line.QtyReceived.Should().Be(0m);
    }

    [Fact]
    public void StockTransferLine_Create_EmptyIds_Fail()
    {
        StockTransferLine.Create(Guid.Empty, Guid.NewGuid(), 5m).IsFailure.Should().BeTrue();
        StockTransferLine.Create(Guid.NewGuid(), Guid.Empty, 5m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransferLine_Create_ZeroOrNegativeQty_Fails()
    {
        StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m).IsFailure.Should().BeTrue();
        StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void StockTransferLine_RecordReceived_Short_And_Full_Succeed()
    {
        var shortLine = StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m).Value!;
        shortLine.RecordReceived(3m).IsSuccess.Should().BeTrue();
        shortLine.QtyReceived.Should().Be(3m);

        var fullLine = StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m).Value!;
        fullLine.RecordReceived(5m).IsSuccess.Should().BeTrue();
        fullLine.QtyReceived.Should().Be(5m);
    }

    [Fact]
    public void StockTransferLine_RecordReceived_Negative_And_OverQty_Fail()
    {
        var line = StockTransferLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m).Value!;

        line.RecordReceived(-1m).IsFailure.Should().BeTrue();
        line.RecordReceived(6m).IsFailure.Should().BeTrue();
        line.QtyReceived.Should().Be(0m);
    }
}

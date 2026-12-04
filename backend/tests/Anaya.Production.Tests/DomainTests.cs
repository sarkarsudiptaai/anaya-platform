using Anaya.Production.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// Pure unit tests for the Production domain entities: factory validation,
/// state-machine guards, and the Id fix (every factory assigns a non-empty
/// Guid at creation time, so outbox rows written before SaveChanges carry
/// the entity's real id — the bug Catalog v1 had). No database needed.
/// </summary>
public sealed class DomainTests
{
    private static readonly DateTimeOffset Today = DateTimeOffset.UtcNow.Date;

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid; two creates differ.
    // ------------------------------------------------------------------

    [Fact]
    public void Bom_Create_AssignsNonEmptyDistinctIds()
    {
        var first = Bom.Create(Guid.NewGuid(), 1, null).Value!;
        var second = Bom.Create(Guid.NewGuid(), 1, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        second.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void BomLine_Create_AssignsNonEmptyDistinctIds()
    {
        var bomId = Guid.NewGuid();
        var first = BomLine.Create(bomId, Guid.NewGuid(), null, 1m, null).Value!;
        var second = BomLine.Create(bomId, Guid.NewGuid(), null, 1m, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void WorkCentre_Create_AssignsNonEmptyDistinctIds()
    {
        var first = WorkCentre.Create("WC-1", "Line 1", 10m, null).Value!;
        var second = WorkCentre.Create("WC-2", "Line 2", 10m, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void WorkOrder_Create_AssignsNonEmptyDistinctIds()
    {
        var first = WorkOrder.Create("WO-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        var second = WorkOrder.Create("WO-2", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void RawMaterialIssue_Create_AssignsNonEmptyDistinctIds()
    {
        var woId = Guid.NewGuid();
        var first = RawMaterialIssue.Create(woId, Guid.NewGuid(), 2m, null).Value!;
        var second = RawMaterialIssue.Create(woId, Guid.NewGuid(), 2m, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ProductionReceipt_Create_AssignsNonEmptyDistinctIds()
    {
        var woId = Guid.NewGuid();
        var first = ProductionReceipt.Create(woId, Guid.NewGuid(), 5m, null).Value!;
        var second = ProductionReceipt.Create(woId, Guid.NewGuid(), 5m, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void QcInspection_Create_AssignsNonEmptyDistinctIds()
    {
        var first = QcInspection.Create("WORK_ORDER", Guid.NewGuid(), null, QcInspection.Pass, null).Value!;
        var second = QcInspection.Create("WORK_ORDER", Guid.NewGuid(), null, QcInspection.Pass, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ByProduct_Create_AssignsNonEmptyDistinctIds()
    {
        var woId = Guid.NewGuid();
        var first = ByProduct.Create(woId, Guid.NewGuid(), 1m, ByProduct.Restock).Value!;
        var second = ByProduct.Create(woId, Guid.NewGuid(), 1m, ByProduct.Restock).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ScrapRecord_Create_AssignsNonEmptyDistinctIds()
    {
        var woId = Guid.NewGuid();
        var first = ScrapRecord.Create(woId, Guid.NewGuid(), 1m, "DAMAGED").Value!;
        var second = ScrapRecord.Create(woId, Guid.NewGuid(), 1m, "DAMAGED").Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void Subcontractor_Create_AssignsNonEmptyDistinctIds()
    {
        var first = Subcontractor.Create(Guid.NewGuid(), null).Value!;
        var second = Subcontractor.Create(Guid.NewGuid(), null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void SubcontractOrder_Create_AssignsNonEmptyDistinctIds()
    {
        var subId = Guid.NewGuid();
        var first = SubcontractOrder.Create(subId, Guid.NewGuid(), 3m).Value!;
        var second = SubcontractOrder.Create(subId, Guid.NewGuid(), 3m).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ProductionCost_Create_AssignsNonEmptyDistinctIds()
    {
        var woId = Guid.NewGuid();
        var first = ProductionCost.Create(woId, 100m, 20m, 10m, null).Value!;
        var second = ProductionCost.Create(woId, 100m, 20m, 10m, null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    // ------------------------------------------------------------------
    // Factory validation.
    // ------------------------------------------------------------------

    [Fact]
    public void Bom_Create_EmptyFgSkuId_Fails()
    {
        var result = Bom.Create(Guid.Empty, 1, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Bom_Create_VersionBelowOne_Fails()
    {
        var result = Bom.Create(Guid.NewGuid(), 0, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Bom_Create_Valid_StartsDraftWithBillVersion()
    {
        var bom = Bom.Create(Guid.NewGuid(), 2, new DateOnly(2026, 12, 1)).Value!;

        bom.Status.Should().Be(Bom.Draft);
        bom.Version.Should().Be(2);
        bom.EffectiveFrom.Should().Be(new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void BomLine_Create_ZeroQtyPerUnit_Fails()
    {
        var result = BomLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 0m, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BomLine_Create_ScrapPctAbove100_Fails()
    {
        var result = BomLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 1m, 101m);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkCentre_Create_EmptyCode_Fails()
    {
        var result = WorkCentre.Create("", "Line 1", null, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkCentre_Create_NegativeCapacity_Fails()
    {
        var result = WorkCentre.Create("WC-1", "Line 1", -1m, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkOrder_Create_EmptyWoNumber_Fails()
    {
        var result = WorkOrder.Create("", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkOrder_Create_ZeroQtyPlanned_Fails()
    {
        var result = WorkOrder.Create("WO-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m, Today, null, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkOrder_Create_PlannedEndBeforeStart_Fails()
    {
        var result = WorkOrder.Create("WO-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m,
            Today, Today.AddDays(-1), null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WorkOrder_Create_Valid_StartsDraftWithZeroProduced()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, "key-1").Value!;

        order.Status.Should().Be(WorkOrder.Draft);
        order.QtyProduced.Should().Be(0m);
        order.IsFullyProduced.Should().BeFalse();
        order.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void RawMaterialIssue_Create_ZeroQty_Fails()
    {
        var result = RawMaterialIssue.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ProductionReceipt_Create_ZeroQty_Fails()
    {
        var result = ProductionReceipt.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void QcInspection_Create_InvalidResult_Fails()
    {
        var result = QcInspection.Create("WORK_ORDER", Guid.NewGuid(), null, "MAYBE", null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void QcInspection_Create_LowercaseReferenceType_IsUpperCased()
    {
        var inspection = QcInspection.Create("work_order", Guid.NewGuid(), null, QcInspection.Pass, null).Value!;

        inspection.ReferenceType.Should().Be("WORK_ORDER");
    }

    [Fact]
    public void ByProduct_Create_InvalidDisposal_Fails()
    {
        var result = ByProduct.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, "SELL");

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ScrapRecord_Create_EmptyReasonCode_Fails()
    {
        var result = ScrapRecord.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, "");

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Subcontractor_Create_EmptySupplierId_Fails()
    {
        var result = Subcontractor.Create(Guid.Empty, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Subcontractor_Create_StartsActive()
    {
        var subcontractor = Subcontractor.Create(Guid.NewGuid(), "Stitching").Value!;

        subcontractor.Status.Should().Be(Subcontractor.Active);
        subcontractor.Capability.Should().Be("Stitching");
    }

    [Fact]
    public void SubcontractOrder_Create_ZeroQty_Fails()
    {
        var result = SubcontractOrder.Create(Guid.NewGuid(), Guid.NewGuid(), 0m);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ProductionCost_Create_NegativeCost_Fails()
    {
        var result = ProductionCost.Create(Guid.NewGuid(), -1m, 0m, 0m, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ProductionCost_Create_NullBasis_DefaultsToWeightedAverage_AndTotalIsSum()
    {
        var cost = ProductionCost.Create(Guid.NewGuid(), 100m, 20m, 10m, null).Value!;

        cost.CostingBasis.Should().Be(ProductionCost.WeightedAverage);
        cost.TotalCost.Should().Be(130m);
    }

    [Fact]
    public void ProductionCost_Update_RecomputesTotal()
    {
        var cost = ProductionCost.Create(Guid.NewGuid(), 100m, 20m, 10m, null).Value!;

        cost.Update(50m, 5m, 5m).IsSuccess.Should().BeTrue();
        cost.TotalCost.Should().Be(60m);
    }

    [Fact]
    public void ProductionCost_Update_NegativeCost_Fails_AndKeepsOldTotal()
    {
        var cost = ProductionCost.Create(Guid.NewGuid(), 100m, 20m, 10m, null).Value!;

        cost.Update(-1m, 0m, 0m).IsFailure.Should().BeTrue();
        cost.TotalCost.Should().Be(130m);
    }

    [Fact]
    public void WorkCentre_Update_EmptyName_Fails()
    {
        var centre = WorkCentre.Create("WC-1", "Line 1", 10m, null).Value!;

        centre.Update("", null, null).IsFailure.Should().BeTrue();
        centre.Name.Should().Be("Line 1");
    }

    [Fact]
    public void WorkCentre_Update_Valid_ChangesNameAndCapacity()
    {
        var centre = WorkCentre.Create("WC-1", "Line 1", 10m, null).Value!;

        centre.Update("Line 1 — renamed", 20m, null).IsSuccess.Should().BeTrue();
        centre.Name.Should().Be("Line 1 — renamed");
        centre.CapacityPerDay.Should().Be(20m);
        centre.Code.Should().Be("WC-1");
    }

    // ------------------------------------------------------------------
    // State machines.
    // ------------------------------------------------------------------

    [Fact]
    public void Bom_Lifecycle_DraftToActiveToArchived()
    {
        var bom = Bom.Create(Guid.NewGuid(), 1, null).Value!;

        bom.Activate().IsSuccess.Should().BeTrue();
        bom.Status.Should().Be(Bom.Active);

        bom.Archive().IsSuccess.Should().BeTrue();
        bom.Status.Should().Be(Bom.Archived);
    }

    [Fact]
    public void Bom_ActivateTwice_Fails()
    {
        var bom = Bom.Create(Guid.NewGuid(), 1, null).Value!;
        bom.Activate();

        bom.Activate().IsFailure.Should().BeTrue();
        bom.Status.Should().Be(Bom.Active);
    }

    [Fact]
    public void Bom_ArchiveDraft_Fails()
    {
        var bom = Bom.Create(Guid.NewGuid(), 1, null).Value!;

        bom.Archive().IsFailure.Should().BeTrue();
        bom.Status.Should().Be(Bom.Draft);
    }

    [Fact]
    public void WorkOrder_FullLifecycle()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;

        order.Release().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.Released);

        order.Start().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.InProgress);

        order.SubmitForQc().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.QcPending);

        order.RecordReceipt(5m).IsSuccess.Should().BeTrue();
        order.QtyProduced.Should().Be(5m);
        order.IsFullyProduced.Should().BeTrue();

        order.Complete().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.Completed);

        order.Close().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.Closed);
    }

    [Fact]
    public void WorkOrder_StartFromDraft_Fails()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;

        order.Start().IsFailure.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.Draft);
    }

    [Fact]
    public void WorkOrder_CompleteFromInProgress_Fails()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        order.Release();
        order.Start();

        order.Complete().IsFailure.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.InProgress);
    }

    [Fact]
    public void WorkOrder_RecordReceipt_OverPlanned_Fails_AndProducesNothing()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        order.Release();
        order.Start();
        order.SubmitForQc();

        order.RecordReceipt(6m).IsFailure.Should().BeTrue();
        order.QtyProduced.Should().Be(0m);
        order.IsFullyProduced.Should().BeFalse();
    }

    [Fact]
    public void WorkOrder_RecordReceipt_PartialThenRest_Succeeds()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        order.Release();
        order.Start();
        order.SubmitForQc();

        order.RecordReceipt(2m).IsSuccess.Should().BeTrue();
        order.QtyProduced.Should().Be(2m);
        order.IsFullyProduced.Should().BeFalse();

        order.RecordReceipt(3m).IsSuccess.Should().BeTrue();
        order.QtyProduced.Should().Be(5m);
        order.IsFullyProduced.Should().BeTrue();
    }

    [Fact]
    public void WorkOrder_RecordReceipt_FromInProgress_Fails()
    {
        var order = WorkOrder.Create("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        order.Release();
        order.Start();

        order.RecordReceipt(1m).IsFailure.Should().BeTrue();
        order.QtyProduced.Should().Be(0m);
    }

    [Fact]
    public void WorkOrder_Cancel_FromDraft_Succeeds_ButNotFromCompleted()
    {
        var draft = WorkOrder.Create("WO-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        draft.Cancel().IsSuccess.Should().BeTrue();
        draft.Status.Should().Be(WorkOrder.Cancelled);

        var completed = WorkOrder.Create("WO-2", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null).Value!;
        completed.Release();
        completed.Start();
        completed.SubmitForQc();
        completed.RecordReceipt(5m);
        completed.Complete();

        completed.Cancel().IsFailure.Should().BeTrue();
        completed.Status.Should().Be(WorkOrder.Completed);
    }

    [Fact]
    public void Subcontractor_ActivateTwice_Fails_AndDeactivateTwice_Fails()
    {
        var subcontractor = Subcontractor.Create(Guid.NewGuid(), null).Value!;

        subcontractor.Activate().IsFailure.Should().BeTrue();

        subcontractor.Deactivate().IsSuccess.Should().BeTrue();
        subcontractor.Status.Should().Be(Subcontractor.Inactive);

        subcontractor.Deactivate().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SubcontractOrder_FullLifecycle()
    {
        var order = SubcontractOrder.Create(Guid.NewGuid(), Guid.NewGuid(), 3m).Value!;

        order.Send().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(SubcontractOrder.Sent);

        order.MarkReceived().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(SubcontractOrder.Received);

        order.Close().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(SubcontractOrder.Closed);
    }

    [Fact]
    public void SubcontractOrder_Cancel_FromSent_Succeeds_ButNotFromReceived()
    {
        var sent = SubcontractOrder.Create(Guid.NewGuid(), Guid.NewGuid(), 3m).Value!;
        sent.Send();

        sent.Cancel().IsSuccess.Should().BeTrue();
        sent.Status.Should().Be(SubcontractOrder.Cancelled);

        var received = SubcontractOrder.Create(Guid.NewGuid(), Guid.NewGuid(), 3m).Value!;
        received.Send();
        received.MarkReceived();

        received.Cancel().IsFailure.Should().BeTrue();
        received.Status.Should().Be(SubcontractOrder.Received);
    }
}

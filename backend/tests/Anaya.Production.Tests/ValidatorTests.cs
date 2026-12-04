using Anaya.Production.Application;
using Anaya.Production.Application.Commands.Boms;
using Anaya.Production.Application.Commands.ByProducts;
using Anaya.Production.Application.Commands.ProductionCosts;
using Anaya.Production.Application.Commands.ProductionReceipts;
using Anaya.Production.Application.Commands.QcInspections;
using Anaya.Production.Application.Commands.RawMaterialIssues;
using Anaya.Production.Application.Commands.ScrapRecords;
using Anaya.Production.Application.Commands.SubcontractOrders;
using Anaya.Production.Application.Commands.Subcontractors;
using Anaya.Production.Application.Commands.WorkCentres;
using Anaya.Production.Application.Commands.WorkOrders;
using Anaya.Production.Application.Queries.Boms;
using Anaya.Production.Application.Queries.ByProducts;
using Anaya.Production.Application.Queries.ProductionCosts;
using Anaya.Production.Application.Queries.ProductionReceipts;
using Anaya.Production.Application.Queries.QcInspections;
using Anaya.Production.Application.Queries.RawMaterialIssues;
using Anaya.Production.Application.Queries.ScrapRecords;
using Anaya.Production.Application.Queries.SubcontractOrders;
using Anaya.Production.Application.Queries.Subcontractors;
using Anaya.Production.Application.Queries.WorkCentres;
using Anaya.Production.Application.Queries.WorkOrders;
using Anaya.Production.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// One valid + one invalid case per validator (31 commands + 12 queries).
/// Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness is checked in handlers, never here. Nested rules report
/// PropertyName as Request.&lt;field&gt; — the "Request." prefix is asserted
/// wherever a *Request record is involved, because the Api's 400 responses
/// surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static readonly DateTimeOffset Today = DateTimeOffset.UtcNow.Date;

    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    // ------------------------------------------------------------------
    // BOM commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateBom_Valid_And_Invalid()
    {
        var validator = new CreateBomCommandValidator();
        Valid(validator, new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 1, null,
            new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, 5m) })));

        Invalid(validator,
            new CreateBomCommand(new CreateBomRequest(Guid.Empty, 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
            "Request.FgSkuId");
        Invalid(validator,
            new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 0, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
            "Request.Version");
        Invalid(validator,
            new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 1, null,
                Array.Empty<CreateBomLineItem>())),
            "Request.Lines");
        Invalid(validator,
            new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 0m, null) })),
            "Request.Lines[0].QtyPerUnit");
        Invalid(validator,
            new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, 101m) })),
            "Request.Lines[0].ScrapPct");
    }

    [Fact]
    public void AddBomLine_Valid_And_Invalid()
    {
        var validator = new AddBomLineCommandValidator();
        Valid(validator, new AddBomLineCommand(Guid.NewGuid(), new AddBomLineRequest(Guid.NewGuid(), null, 1m, null)));

        Invalid(validator,
            new AddBomLineCommand(Guid.Empty, new AddBomLineRequest(Guid.NewGuid(), null, 1m, null)),
            "BomId");
        Invalid(validator,
            new AddBomLineCommand(Guid.NewGuid(), new AddBomLineRequest(Guid.NewGuid(), null, 0m, null)),
            "Request.QtyPerUnit");
        Invalid(validator,
            new AddBomLineCommand(Guid.NewGuid(), new AddBomLineRequest(Guid.NewGuid(), null, 1m, 101m)),
            "Request.ScrapPct");
    }

    [Fact]
    public void RemoveBomLine_Valid_And_Invalid()
    {
        var validator = new RemoveBomLineCommandValidator();
        Valid(validator, new RemoveBomLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveBomLineCommand(Guid.Empty, Guid.NewGuid()), "BomId");
        Invalid(validator, new RemoveBomLineCommand(Guid.NewGuid(), Guid.Empty), "BomLineId");
    }

    [Fact]
    public void ActivateBom_Valid_And_Invalid()
    {
        var validator = new ActivateBomCommandValidator();
        Valid(validator, new ActivateBomCommand(Guid.NewGuid()));
        Invalid(validator, new ActivateBomCommand(Guid.Empty), "BomId");
    }

    [Fact]
    public void ArchiveBom_Valid_And_Invalid()
    {
        var validator = new ArchiveBomCommandValidator();
        Valid(validator, new ArchiveBomCommand(Guid.NewGuid()));
        Invalid(validator, new ArchiveBomCommand(Guid.Empty), "BomId");
    }

    // ------------------------------------------------------------------
    // Work centre commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateWorkCentre_Valid_And_Invalid()
    {
        var validator = new CreateWorkCentreCommandValidator();
        Valid(validator, new CreateWorkCentreCommand(new CreateWorkCentreRequest("WC-1", "Line 1", 10m, null)));

        Invalid(validator,
            new CreateWorkCentreCommand(new CreateWorkCentreRequest("", "Line 1", null, null)),
            "Request.Code");
        Invalid(validator,
            new CreateWorkCentreCommand(new CreateWorkCentreRequest("WC-1", "Line 1", -1m, null)),
            "Request.CapacityPerDay");
    }

    [Fact]
    public void UpdateWorkCentre_Valid_And_Invalid()
    {
        var validator = new UpdateWorkCentreCommandValidator();
        Valid(validator, new UpdateWorkCentreCommand(Guid.NewGuid(), new UpdateWorkCentreRequest("Line 1", 10m, null)));

        Invalid(validator,
            new UpdateWorkCentreCommand(Guid.Empty, new UpdateWorkCentreRequest("Line 1", null, null)),
            "WorkCentreId");
        Invalid(validator,
            new UpdateWorkCentreCommand(Guid.NewGuid(), new UpdateWorkCentreRequest("", null, null)),
            "Request.Name");
    }

    [Fact]
    public void DeleteWorkCentre_Valid_And_Invalid()
    {
        var validator = new DeleteWorkCentreCommandValidator();
        Valid(validator, new DeleteWorkCentreCommand(Guid.NewGuid()));
        Invalid(validator, new DeleteWorkCentreCommand(Guid.Empty), "WorkCentreId");
    }

    // ------------------------------------------------------------------
    // Work order commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateWorkOrder_Valid_And_Invalid()
    {
        var validator = new CreateWorkOrderCommandValidator();
        Valid(validator, new CreateWorkOrderCommand(
            new CreateWorkOrderRequest("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, Today.AddDays(2), null)));

        Invalid(validator, new CreateWorkOrderCommand(
            new CreateWorkOrderRequest("", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null)),
            "Request.WoNumber");
        Invalid(validator, new CreateWorkOrderCommand(
            new CreateWorkOrderRequest("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m, Today, null, null)),
            "Request.QtyPlanned");
        Invalid(validator, new CreateWorkOrderCommand(
            new CreateWorkOrderRequest("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, default, null, null)),
            "Request.PlannedStart");
        Invalid(validator, new CreateWorkOrderCommand(
            new CreateWorkOrderRequest("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, Today.AddDays(-1), null)),
            "Request.PlannedEnd");
    }

    [Theory]
    [InlineData("Release")]
    [InlineData("Start")]
    [InlineData("SubmitForQc")]
    [InlineData("Complete")]
    [InlineData("Close")]
    [InlineData("Cancel")]
    public void WorkOrderLifecycle_Valid_And_Invalid(string action)
    {
        var id = Guid.NewGuid();
        switch (action)
        {
            case "Release":
                var release = new ReleaseWorkOrderCommandValidator();
                Valid(release, new ReleaseWorkOrderCommand(id));
                Invalid(release, new ReleaseWorkOrderCommand(Guid.Empty), "WorkOrderId");
                break;
            case "Start":
                var start = new StartWorkOrderCommandValidator();
                Valid(start, new StartWorkOrderCommand(id));
                Invalid(start, new StartWorkOrderCommand(Guid.Empty), "WorkOrderId");
                break;
            case "SubmitForQc":
                var submit = new SubmitWorkOrderForQcCommandValidator();
                Valid(submit, new SubmitWorkOrderForQcCommand(id));
                Invalid(submit, new SubmitWorkOrderForQcCommand(Guid.Empty), "WorkOrderId");
                break;
            case "Complete":
                var complete = new CompleteWorkOrderCommandValidator();
                Valid(complete, new CompleteWorkOrderCommand(id));
                Invalid(complete, new CompleteWorkOrderCommand(Guid.Empty), "WorkOrderId");
                break;
            case "Close":
                var close = new CloseWorkOrderCommandValidator();
                Valid(close, new CloseWorkOrderCommand(id));
                Invalid(close, new CloseWorkOrderCommand(Guid.Empty), "WorkOrderId");
                break;
            default:
                var cancel = new CancelWorkOrderCommandValidator();
                Valid(cancel, new CancelWorkOrderCommand(id));
                Invalid(cancel, new CancelWorkOrderCommand(Guid.Empty), "WorkOrderId");
                break;
        }
    }

    // ------------------------------------------------------------------
    // Issue / receipt / QC / by-product / scrap.
    // ------------------------------------------------------------------

    [Fact]
    public void IssueRawMaterial_Valid_And_Invalid()
    {
        var validator = new IssueRawMaterialCommandValidator();
        Valid(validator, new IssueRawMaterialCommand(new IssueRawMaterialRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, null)));

        Invalid(validator,
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(Guid.Empty, Guid.NewGuid(), 2m, null)),
            "Request.WoId");
        Invalid(validator,
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, null)),
            "Request.QtyIssued");
    }

    [Fact]
    public void PostProductionReceipt_Valid_And_Invalid()
    {
        var validator = new PostProductionReceiptCommandValidator();
        Valid(validator, new PostProductionReceiptCommand(new PostProductionReceiptRequest(Guid.NewGuid(), Guid.NewGuid(), 5m, null)));

        Invalid(validator,
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, null)),
            "Request.QtyReceived");
        Invalid(validator,
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(Guid.NewGuid(), Guid.Empty, 5m, null)),
            "Request.FgSkuId");
    }

    [Fact]
    public void RecordQcInspection_Valid_And_Invalid()
    {
        var validator = new RecordQcInspectionCommandValidator();
        Valid(validator, new RecordQcInspectionCommand(
            new RecordQcInspectionRequest("WORK_ORDER", Guid.NewGuid(), null, QcInspection.Pass, null)));

        Invalid(validator, new RecordQcInspectionCommand(
            new RecordQcInspectionRequest("", Guid.NewGuid(), null, QcInspection.Pass, null)),
            "Request.ReferenceType");
        Invalid(validator, new RecordQcInspectionCommand(
            new RecordQcInspectionRequest("WORK_ORDER", Guid.NewGuid(), null, "MAYBE", null)),
            "Request.Result");
        Invalid(validator, new RecordQcInspectionCommand(
            new RecordQcInspectionRequest("WORK_ORDER", Guid.NewGuid(), null, QcInspection.Pass, new string('x', 1001))),
            "Request.Remarks");
    }

    [Fact]
    public void RecordByProduct_Valid_And_Invalid()
    {
        var validator = new RecordByProductCommandValidator();
        Valid(validator, new RecordByProductCommand(new RecordByProductRequest(Guid.NewGuid(), Guid.NewGuid(), 1m, ByProduct.Restock)));

        Invalid(validator,
            new RecordByProductCommand(new RecordByProductRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, ByProduct.Restock)),
            "Request.Qty");
        Invalid(validator,
            new RecordByProductCommand(new RecordByProductRequest(Guid.NewGuid(), Guid.NewGuid(), 1m, "SELL")),
            "Request.Disposal");
    }

    [Fact]
    public void RecordScrap_Valid_And_Invalid()
    {
        var validator = new RecordScrapCommandValidator();
        Valid(validator, new RecordScrapCommand(new RecordScrapRequest(Guid.NewGuid(), Guid.NewGuid(), 1m, "DAMAGED")));

        Invalid(validator,
            new RecordScrapCommand(new RecordScrapRequest(Guid.NewGuid(), Guid.NewGuid(), 1m, "")),
            "Request.ReasonCode");
        Invalid(validator,
            new RecordScrapCommand(new RecordScrapRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, "DAMAGED")),
            "Request.Qty");
    }

    // ------------------------------------------------------------------
    // Subcontractors and subcontract orders.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateSubcontractor_Valid_And_Invalid()
    {
        var validator = new CreateSubcontractorCommandValidator();
        Valid(validator, new CreateSubcontractorCommand(new CreateSubcontractorRequest(Guid.NewGuid(), "Stitching")));

        Invalid(validator,
            new CreateSubcontractorCommand(new CreateSubcontractorRequest(Guid.Empty, null)),
            "Request.SupplierId");
        Invalid(validator,
            new CreateSubcontractorCommand(new CreateSubcontractorRequest(Guid.NewGuid(), new string('x', 501))),
            "Request.Capability");
    }

    [Theory]
    [InlineData("Activate")]
    [InlineData("Deactivate")]
    [InlineData("Delete")]
    public void SubcontractorLifecycle_Valid_And_Invalid(string action)
    {
        var id = Guid.NewGuid();
        switch (action)
        {
            case "Activate":
                var activate = new ActivateSubcontractorCommandValidator();
                Valid(activate, new ActivateSubcontractorCommand(id));
                Invalid(activate, new ActivateSubcontractorCommand(Guid.Empty), "SubcontractorId");
                break;
            case "Deactivate":
                var deactivate = new DeactivateSubcontractorCommandValidator();
                Valid(deactivate, new DeactivateSubcontractorCommand(id));
                Invalid(deactivate, new DeactivateSubcontractorCommand(Guid.Empty), "SubcontractorId");
                break;
            default:
                var delete = new DeleteSubcontractorCommandValidator();
                Valid(delete, new DeleteSubcontractorCommand(id));
                Invalid(delete, new DeleteSubcontractorCommand(Guid.Empty), "SubcontractorId");
                break;
        }
    }

    [Fact]
    public void CreateSubcontractOrder_Valid_And_Invalid()
    {
        var validator = new CreateSubcontractOrderCommandValidator();
        Valid(validator, new CreateSubcontractOrderCommand(new CreateSubcontractOrderRequest(Guid.NewGuid(), Guid.NewGuid(), 3m)));

        Invalid(validator,
            new CreateSubcontractOrderCommand(new CreateSubcontractOrderRequest(Guid.NewGuid(), Guid.NewGuid(), 0m)),
            "Request.Qty");
        Invalid(validator,
            new CreateSubcontractOrderCommand(new CreateSubcontractOrderRequest(Guid.Empty, Guid.NewGuid(), 3m)),
            "Request.SubcontractorId");
    }

    [Theory]
    [InlineData("Send")]
    [InlineData("MarkReceived")]
    [InlineData("Close")]
    [InlineData("Cancel")]
    public void SubcontractOrderLifecycle_Valid_And_Invalid(string action)
    {
        var id = Guid.NewGuid();
        switch (action)
        {
            case "Send":
                var send = new SendSubcontractOrderCommandValidator();
                Valid(send, new SendSubcontractOrderCommand(id));
                Invalid(send, new SendSubcontractOrderCommand(Guid.Empty), "SubcontractOrderId");
                break;
            case "MarkReceived":
                var received = new MarkSubcontractOrderReceivedCommandValidator();
                Valid(received, new MarkSubcontractOrderReceivedCommand(id));
                Invalid(received, new MarkSubcontractOrderReceivedCommand(Guid.Empty), "SubcontractOrderId");
                break;
            case "Close":
                var close = new CloseSubcontractOrderCommandValidator();
                Valid(close, new CloseSubcontractOrderCommand(id));
                Invalid(close, new CloseSubcontractOrderCommand(Guid.Empty), "SubcontractOrderId");
                break;
            default:
                var cancel = new CancelSubcontractOrderCommandValidator();
                Valid(cancel, new CancelSubcontractOrderCommand(id));
                Invalid(cancel, new CancelSubcontractOrderCommand(Guid.Empty), "SubcontractOrderId");
                break;
        }
    }

    // ------------------------------------------------------------------
    // Production costs.
    // ------------------------------------------------------------------

    [Fact]
    public void RecordProductionCost_Valid_And_Invalid()
    {
        var validator = new RecordProductionCostCommandValidator();
        Valid(validator, new RecordProductionCostCommand(new RecordProductionCostRequest(Guid.NewGuid(), 100m, 20m, 10m, null)));

        Invalid(validator,
            new RecordProductionCostCommand(new RecordProductionCostRequest(Guid.Empty, 100m, 20m, 10m, null)),
            "Request.WoId");
        Invalid(validator,
            new RecordProductionCostCommand(new RecordProductionCostRequest(Guid.NewGuid(), -1m, 20m, 10m, null)),
            "Request.MaterialCost");
    }

    [Fact]
    public void UpdateProductionCost_Valid_And_Invalid()
    {
        var validator = new UpdateProductionCostCommandValidator();
        Valid(validator, new UpdateProductionCostCommand(Guid.NewGuid(), new UpdateProductionCostRequest(50m, 5m, 5m)));

        Invalid(validator,
            new UpdateProductionCostCommand(Guid.Empty, new UpdateProductionCostRequest(50m, 5m, 5m)),
            "ProductionCostId");
        Invalid(validator,
            new UpdateProductionCostCommand(Guid.NewGuid(), new UpdateProductionCostRequest(50m, -1m, 5m)),
            "Request.LabourCost");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetBomById_Valid_And_Invalid()
    {
        var validator = new GetBomByIdQueryValidator();
        Valid(validator, new GetBomByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetBomByIdQuery(Guid.Empty), "BomId");
    }

    [Fact]
    public void ListBoms_Valid_And_Invalid()
    {
        var validator = new ListBomsQueryValidator();
        Valid(validator, new ListBomsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListBomsQuery(new PaginationParams(1, 20), Guid.NewGuid(), 2, Bom.Active));

        Invalid(validator, new ListBomsQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListBomsQuery(new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListBomsQuery(new PaginationParams(1, 20), null, null, "BOGUS"), "Status");
        Invalid(validator, new ListBomsQuery(new PaginationParams(1, 20), null, 0, null), "Version");
    }

    [Fact]
    public void ListBomLines_Valid_And_Invalid()
    {
        var validator = new ListBomLinesQueryValidator();
        Valid(validator, new ListBomLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListBomLinesQuery(Guid.Empty, new PaginationParams(1, 20)), "BomId");
        Invalid(validator, new ListBomLinesQuery(Guid.NewGuid(), new PaginationParams(1, 0)), "Paging.PageSize");
    }

    [Fact]
    public void GetActiveBomForSku_Valid_And_Invalid()
    {
        var validator = new GetActiveBomForSkuQueryValidator();
        Valid(validator, new GetActiveBomForSkuQuery(Guid.NewGuid()));
        Invalid(validator, new GetActiveBomForSkuQuery(Guid.Empty), "FgSkuId");
    }

    [Fact]
    public void GetWorkCentreById_Valid_And_Invalid()
    {
        var validator = new GetWorkCentreByIdQueryValidator();
        Valid(validator, new GetWorkCentreByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetWorkCentreByIdQuery(Guid.Empty), "WorkCentreId");
    }

    [Fact]
    public void ListWorkCentres_Valid_And_Invalid()
    {
        var validator = new ListWorkCentresQueryValidator();
        Valid(validator, new ListWorkCentresQuery(new PaginationParams(1, 20), "cut"));

        Invalid(validator, new ListWorkCentresQuery(new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListWorkCentresQuery(new PaginationParams(1, 20), new string('x', 201)), "Search");
    }

    [Fact]
    public void GetWorkOrderById_Valid_And_Invalid()
    {
        var validator = new GetWorkOrderByIdQueryValidator();
        Valid(validator, new GetWorkOrderByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetWorkOrderByIdQuery(Guid.Empty), "WorkOrderId");
    }

    [Fact]
    public void ListWorkOrders_Valid_And_Invalid()
    {
        var validator = new ListWorkOrdersQueryValidator();
        Valid(validator, new ListWorkOrdersQuery(new PaginationParams(1, 20), null, null, WorkOrder.Released, "WO-"));

        Invalid(validator, new ListWorkOrdersQuery(new PaginationParams(1, 20), null, null, "BOGUS", null), "Status");
        Invalid(validator, new ListWorkOrdersQuery(new PaginationParams(1, 20), null, null, null, new string('x', 201)), "Search");
    }

    [Fact]
    public void GetRawMaterialIssueById_Valid_And_Invalid()
    {
        var validator = new GetRawMaterialIssueByIdQueryValidator();
        Valid(validator, new GetRawMaterialIssueByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetRawMaterialIssueByIdQuery(Guid.Empty), "RawMaterialIssueId");
    }

    [Fact]
    public void ListRawMaterialIssues_Valid_And_Invalid()
    {
        var validator = new ListRawMaterialIssuesQueryValidator();
        Valid(validator, new ListRawMaterialIssuesQuery(new PaginationParams(1, 20), Guid.NewGuid(), null));

        Invalid(validator, new ListRawMaterialIssuesQuery(new PaginationParams(1, 20), Guid.Empty, null), "WoId");
        Invalid(validator, new ListRawMaterialIssuesQuery(new PaginationParams(1, 20), null, Guid.Empty), "RawSkuId");
    }

    [Fact]
    public void GetProductionReceiptById_Valid_And_Invalid()
    {
        var validator = new GetProductionReceiptByIdQueryValidator();
        Valid(validator, new GetProductionReceiptByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetProductionReceiptByIdQuery(Guid.Empty), "ProductionReceiptId");
    }

    [Fact]
    public void ListProductionReceipts_Valid_And_Invalid()
    {
        var validator = new ListProductionReceiptsQueryValidator();
        Valid(validator, new ListProductionReceiptsQuery(new PaginationParams(1, 20), Guid.NewGuid(), null));

        Invalid(validator, new ListProductionReceiptsQuery(new PaginationParams(1, 20), Guid.Empty, null), "WoId");
        Invalid(validator, new ListProductionReceiptsQuery(new PaginationParams(1, 20), null, Guid.Empty), "FgSkuId");
    }

    [Fact]
    public void GetByProductById_Valid_And_Invalid()
    {
        var validator = new GetByProductByIdQueryValidator();
        Valid(validator, new GetByProductByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetByProductByIdQuery(Guid.Empty), "ByProductId");
    }

    [Fact]
    public void ListByProducts_Valid_And_Invalid()
    {
        var validator = new ListByProductsQueryValidator();
        Valid(validator, new ListByProductsQuery(new PaginationParams(1, 20), Guid.NewGuid(), null, ByProduct.Restock));

        Invalid(validator, new ListByProductsQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "WoId");
        Invalid(validator, new ListByProductsQuery(new PaginationParams(1, 20), null, null, "SELL"), "Disposal");
    }

    [Fact]
    public void GetQcInspectionById_Valid_And_Invalid()
    {
        var validator = new GetQcInspectionByIdQueryValidator();
        Valid(validator, new GetQcInspectionByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetQcInspectionByIdQuery(Guid.Empty), "QcInspectionId");
    }

    [Fact]
    public void ListQcInspections_Valid_And_Invalid()
    {
        var validator = new ListQcInspectionsQueryValidator();
        Valid(validator, new ListQcInspectionsQuery(new PaginationParams(1, 20), "WORK_ORDER", Guid.NewGuid(), QcInspection.Pass));

        Invalid(validator, new ListQcInspectionsQuery(new PaginationParams(1, 20), null, null, "MAYBE"), "Result");
        Invalid(validator, new ListQcInspectionsQuery(new PaginationParams(1, 20), null, Guid.Empty, null), "ReferenceId");
    }

    [Fact]
    public void GetScrapRecordById_Valid_And_Invalid()
    {
        var validator = new GetScrapRecordByIdQueryValidator();
        Valid(validator, new GetScrapRecordByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetScrapRecordByIdQuery(Guid.Empty), "ScrapRecordId");
    }

    [Fact]
    public void ListScrapRecords_Valid_And_Invalid()
    {
        var validator = new ListScrapRecordsQueryValidator();
        Valid(validator, new ListScrapRecordsQuery(new PaginationParams(1, 20), Guid.NewGuid(), null, "DAMAGED"));

        Invalid(validator, new ListScrapRecordsQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "WoId");
        Invalid(validator, new ListScrapRecordsQuery(new PaginationParams(1, 20), null, null, new string('x', 65)), "ReasonCode");
    }

    [Fact]
    public void GetProductionCostByWorkOrder_Valid_And_Invalid()
    {
        var validator = new GetProductionCostByWorkOrderQueryValidator();
        Valid(validator, new GetProductionCostByWorkOrderQuery(Guid.NewGuid()));
        Invalid(validator, new GetProductionCostByWorkOrderQuery(Guid.Empty), "WoId");
    }

    [Fact]
    public void ListProductionCosts_Valid_And_Invalid()
    {
        var validator = new ListProductionCostsQueryValidator();
        Valid(validator, new ListProductionCostsQuery(new PaginationParams(1, 20), ProductionCost.WeightedAverage));

        Invalid(validator, new ListProductionCostsQuery(new PaginationParams(1, 20), new string('x', 33)), "CostingBasis");
        Invalid(validator, new ListProductionCostsQuery(new PaginationParams(0, 20), null), "Paging.Page");
    }

    [Fact]
    public void GetSubcontractOrderById_Valid_And_Invalid()
    {
        var validator = new GetSubcontractOrderByIdQueryValidator();
        Valid(validator, new GetSubcontractOrderByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetSubcontractOrderByIdQuery(Guid.Empty), "SubcontractOrderId");
    }

    [Fact]
    public void ListSubcontractOrders_Valid_And_Invalid()
    {
        var validator = new ListSubcontractOrdersQueryValidator();
        Valid(validator, new ListSubcontractOrdersQuery(new PaginationParams(1, 20), Guid.NewGuid(), null, SubcontractOrder.Sent));

        Invalid(validator, new ListSubcontractOrdersQuery(new PaginationParams(1, 20), null, null, "BOGUS"), "Status");
        Invalid(validator, new ListSubcontractOrdersQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "SubcontractorId");
    }

    [Fact]
    public void GetSubcontractorById_Valid_And_Invalid()
    {
        var validator = new GetSubcontractorByIdQueryValidator();
        Valid(validator, new GetSubcontractorByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetSubcontractorByIdQuery(Guid.Empty), "SubcontractorId");
    }

    [Fact]
    public void ListSubcontractors_Valid_And_Invalid()
    {
        var validator = new ListSubcontractorsQueryValidator();
        Valid(validator, new ListSubcontractorsQuery(new PaginationParams(1, 20), Subcontractor.Active));

        Invalid(validator, new ListSubcontractorsQuery(new PaginationParams(1, 20), "BOGUS"), "Status");
        Invalid(validator, new ListSubcontractorsQuery(new PaginationParams(1, 101), null), "Paging.PageSize");
    }
}

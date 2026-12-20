using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Handheld;
using Anaya.Pos.Application.Queries.Handheld;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>Slice 7 S-E6.6–S-E6.8: handheld task inbox (claim
/// attribution on a shared device), label print queue (reprint linked,
/// printed only on confirmation), scan price-check from the pack.</summary>
public sealed class Slice7HandheldTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid OperatorA = Guid.NewGuid();
    private static readonly Guid OperatorB = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();
    private static readonly Guid PriceListId = Guid.NewGuid();

    private sealed class FakeTasks : InMemoryRepository<HandheldTask>,
        IHandheldTaskRepository { }
    private sealed class FakeLabels : InMemoryRepository<LabelPrintJob>,
        ILabelPrintJobRepository { }

    private static PosActor Actor(Guid id) => PosActor.Unrestricted(id,
        "pos.handheld.read", "pos.handheld.manage", "pos.label.print");

    [Fact]
    public async Task Task_ClaimIsAttributable_SecondOperatorCannotTakeIt()
    {
        var tasks = new FakeTasks();
        var uow = new FakeUnitOfWork();
        uow.RegisterFlush(tasks.Flush);
        var created = await new CreateHandheldTaskCommandHandler(tasks, uow)
            .Handle(new CreateHandheldTaskCommand(
                new CreateHandheldTaskRequest(StoreId, null, null, "COUNT",
                    "Count aisle 4", null, 20), Actor(OperatorA)), default);
        created.IsSuccess.Should().BeTrue(created.Error?.Message);

        var claim = await new ClaimHandheldTaskCommandHandler(tasks, uow)
            .Handle(new ClaimHandheldTaskCommand(created.Value!.Id,
                new ClaimHandheldTaskRequest(), Actor(OperatorA)), default);
        claim.IsSuccess.Should().BeTrue();
        claim.Value!.OperatorId.Should().Be(OperatorA);
        claim.Value.Status.Should().Be(HandheldTask.Claimed);

        var steal = await new ClaimHandheldTaskCommandHandler(tasks, uow)
            .Handle(new ClaimHandheldTaskCommand(created.Value.Id,
                new ClaimHandheldTaskRequest(), Actor(OperatorB)), default);
        steal.IsFailure.Should().BeTrue();

        var progress = await new ReportHandheldProgressCommandHandler(tasks, uow)
            .Handle(new ReportHandheldProgressCommand(created.Value.Id,
                new HandheldProgressRequest(12, 340m), Actor(OperatorA)),
                default);
        progress.Value!.ScannedLines.Should().Be(12);

        var done = await new CompleteHandheldTaskCommandHandler(tasks, uow)
            .Handle(new CompleteHandheldTaskCommand(created.Value.Id,
                new CompleteHandheldTaskRequest("done"), Actor(OperatorA)),
                default);
        done.Value!.Status.Should().Be(HandheldTask.Completed);
        done.Value.CompletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task LabelQueue_PrintedOnlyOnConfirmation_ReprintLinked()
    {
        var jobs = new FakeLabels();
        var uow = new FakeUnitOfWork();
        uow.RegisterFlush(jobs.Flush);
        var queued = await new QueueLabelPrintJobCommandHandler(jobs, uow)
            .Handle(new QueueLabelPrintJobCommand(
                new CreateLabelPrintJobRequest(StoreId, null, "SHELF_EDGE",
                    "{\"skuCode\":\"SKU1\",\"price\":105}", null, 2),
                Actor(OperatorA)), default);
        queued.IsSuccess.Should().BeTrue(queued.Error?.Message);
        queued.Value!.Status.Should().Be(LabelPrintJob.Queued);

        var failed = await new MarkLabelFailedCommandHandler(jobs, uow)
            .Handle(new MarkLabelFailedCommand(queued.Value.Id,
                new FailLabelPrintJobRequest("paper jam"), Actor(OperatorA)),
                default);
        failed.Value!.Status.Should().Be(LabelPrintJob.Failed);

        var reprint = await new ReprintLabelCommandHandler(jobs, uow)
            .Handle(new ReprintLabelCommand(queued.Value.Id, Actor(OperatorA)),
                default);
        reprint.IsSuccess.Should().BeTrue();
        reprint.Value!.ReprintOfJobId.Should().Be(queued.Value.Id);
        reprint.Value.Status.Should().Be(LabelPrintJob.Queued);

        var printed = await new MarkLabelPrintedCommandHandler(jobs, uow)
            .Handle(new MarkLabelPrintedCommand(reprint.Value.Id,
                Actor(OperatorA)), default);
        printed.Value!.Status.Should().Be(LabelPrintJob.Printed);
        var again = await new MarkLabelPrintedCommandHandler(jobs, uow)
            .Handle(new MarkLabelPrintedCommand(reprint.Value.Id,
                Actor(OperatorA)), default);
        again.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task PriceCheck_ReadsPackPrice_NeverStartsSale()
    {
        var pack = new Slice4DeviceSyncTests.FakePack();
        pack.Items.Add(MasterPackItem.Create("ALL", MasterPackItem.Sku,
            SkuId, SkuId,
            $$"""{"skuId":"{{SkuId}}","skuCode":"SKU1","name":"Rice","barcode":"8901111111111","hsnCode":"1006","isActive":true}""",
            true, false));
        pack.Items.Add(MasterPackItem.Create(
            MasterPackItem.PriceListScope(PriceListId), MasterPackItem.Price,
            SkuId, SkuId,
            $$"""{"skuId":"{{SkuId}}","mrp":120,"sellingPrice":105}""",
            true, false));
        var assignments = new Slice4DeviceSyncTests.FakeAssignments();
        assignments.Seed(StorePriceListAssignment.Create(StoreId,
            PriceListId, null).Value!);

        var result = await new PriceCheckQueryHandler(pack, null, assignments)
            .Handle(new PriceCheckQuery(SkuId, StoreId, Actor(OperatorA)),
                default);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.SellingPrice.Should().Be(105m);
        result.Value.Mrp.Should().Be(120m);
        result.Value.Sellability.Should().Be("SELLABLE");
        result.Value.PriceSource.Should().Be("SERVER_PACK");

        var unknown = await new PriceCheckQueryHandler(pack, null, assignments)
            .Handle(new PriceCheckQuery(Guid.NewGuid(), StoreId,
                Actor(OperatorA)), default);
        unknown.IsFailure.Should().BeTrue();
    }
}

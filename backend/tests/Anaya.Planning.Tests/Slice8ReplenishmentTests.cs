using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Replenishment;
using Anaya.Planning.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;
namespace Anaya.Planning.Tests;
/// <summary>Slice 8 S-E8.4/S-E8.5: parameters + signal engine.</summary>
public sealed class Slice8ReplenishmentTests
{
    private static readonly Guid SkuId = Guid.NewGuid();
    private static readonly Guid StoreId = Guid.NewGuid();

    [Fact]
    public void Signal_TriggersBeforeAtpZero_UsesInTransitAndLeadDemand()
    {
        var p = ReplenishmentParameter.Create(SkuId, StoreId, 20m, 10m, 100m, 5m,
            3, 12m, "PO", Guid.NewGuid(), null).Value!;
        // ATP 30 + in-transit 10 - lead demand 15 = 25 > ROP 20: no trigger.
        ReplenishmentSignalEngine.Evaluate(p, 30m, 10m, 5m).Triggered.Should().BeFalse();
        // ATP 15 + 0 - 15 = 0 <= 20: trigger, order to max 100 rounded to 12s = 108.
        var signal = ReplenishmentSignalEngine.Evaluate(p, 15m, 0m, 5m);
        signal.Triggered.Should().BeTrue();
        signal.SuggestedQty.Should().Be(108m);
    }

    [Fact]
    public async Task EvaluateSignal_CreatesPendingSuggestionOnce_WithLinkage()
    {
        var parameters = new List<ReplenishmentParameter>();
        var suggestions = new List<ReplenishmentSuggestion>();
        var paramRepo = new FakeReplenishmentParameterRepository(parameters);
        var suggestionRepo = new FakeReplenishmentSuggestionRepository(suggestions);
        var uow = new FakeUnitOfWork();
        uow.RegisterFlush(paramRepo.Flush);
        uow.RegisterFlush(suggestionRepo.Flush);
        var upsert = new UpsertReplenishmentParameterCommandHandler(paramRepo, uow);
        var supplier = Guid.NewGuid();
        (await upsert.Handle(new UpsertReplenishmentParameterCommand(
            new UpsertReplenishmentParameterRequest(SkuId, StoreId, 20m, 10m, 100m, 5m,
                2, 0m, "PO", supplier, null)), default)).IsSuccess.Should().BeTrue();

        var handler = new EvaluateReplenishmentSignalCommandHandler(
            paramRepo, suggestionRepo, uow, new RecordingOutboxWriter(),
            new FixedTenantProvider(Guid.NewGuid()));
        var first = await handler.Handle(new EvaluateReplenishmentSignalCommand(
            new EvaluateReplenishmentSignalRequest(SkuId, StoreId, 10m, 0m, 0m)), default);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Value!.Triggered.Should().BeTrue();
        first.Value.Suggestion.Should().NotBeNull();
        suggestions.Should().HaveCount(1);
        suggestions[0].SupplierId.Should().Be(supplier);
        suggestions[0].AtpAtSignal.Should().Be(10m);
        var second = await handler.Handle(new EvaluateReplenishmentSignalCommand(
            new EvaluateReplenishmentSignalRequest(SkuId, StoreId, 10m, 0m, 0m)), default);
        second.Value!.AlreadyPending.Should().BeTrue();
        suggestions.Should().HaveCount(1);
    }

    [Fact]
    public void Parameter_TransferNeedsDifferentFromStore()
    {
        ReplenishmentParameter.Create(SkuId, StoreId, 1m, 1m, 10m, 0m, 1, 0m,
            "TRANSFER", null, StoreId).IsFailure.Should().BeTrue();
    }
}

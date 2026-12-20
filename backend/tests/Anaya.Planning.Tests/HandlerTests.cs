using System.Linq.Expressions;
using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Assortments;
using Anaya.Planning.Application.Commands.ForecastEvaluations;
using Anaya.Planning.Application.Commands.Forecasts;
using Anaya.Planning.Application.Commands.OtbBudgets;
using Anaya.Planning.Application.Commands.Plans;
using Anaya.Planning.Application.Commands.ReplenishmentSuggestions;
using Anaya.Planning.Application.Queries.Assortments;
using Anaya.Planning.Application.Queries.ForecastEvaluations;
using Anaya.Planning.Application.Queries.Forecasts;
using Anaya.Planning.Application.Queries.OtbBudgets;
using Anaya.Planning.Application.Queries.Plans;
using Anaya.Planning.Application.Queries.ReplenishmentSuggestions;
using Anaya.Planning.Application.Repositories;
using Anaya.Planning.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>
/// Handler tests for the Planning service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: the plan lifecycle (DRAFT → APPROVED, an approved plan is never
/// edited or deleted), the forecast lifecycle (one forecast per SKU +
/// store + period per tenant; a forecast that has been evaluated is a
/// measured record and is no longer edited, re-recorded or deleted), the
/// forecast evaluation (append-only per K47 — WAPE never negative, Bias
/// signed; the caller computes the measures, the handler only records
/// them), the replenishment suggestion lifecycle (PENDING → APPROVED /
/// REJECTED → ORDERED; approval is a person and never orders stock by
/// itself), the OTB budget (a planning figure only — spending past the
/// budget is recorded, not refused; a budget with recorded spending is
/// never deleted), the assortment lifecycle (one listing per store + SKU
/// per tenant; delisting is a status change, not a delete — a LISTED
/// assortment is never deleted outright), and that every outbox write
/// forwards the entity's real id (the Catalog v1 Guid.Empty bug must not
/// recur).
///
/// VERIFIED handler surface (read from Anaya.Planning.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (23): Create/Update/Approve/DeletePlan, Create/Update/
///     RecordActualQty/DeleteForecast, CreateForecastEvaluation, Create/
///     Approve/Reject/MarkOrdered/DeleteReplenishmentSuggestion, Create/
///     Update/Delist/Relist/DeleteAssortment, Create/Update/RecordSpending/
///     DeleteOtbBudget.
///   Queries (12): Get/List for all six aggregates, with the filters the
///     controllers pass (plans by type / period / status / store;
///     forecasts by SKU / store / period; evaluations by forecast;
///     suggestions by SKU / store / status; OTB budgets by period /
///     category; assortments by store / SKU / status).
///   Consumers (0): Planning publishes only — actual quantities arrive
///     through this API via RecordActualQty, not by inbound events (a
///     consumer on POS's PosSaleCompleted or Inventory's
///     InventoryStockAdjusted would need the actuals-aggregation rule,
///     and the DDL carries no such rule). IInboxStore exists only because
///     Infrastructure's EfInboxStore implements it (the Warehouse lesson);
///     the DB tests still prove it records exactly once.
///   Outbox events (12, Shared.Contracts): PlanCreated / PlanApproved
///     (aggregate "Plan"), ForecastRecorded ("Forecast"),
///     ForecastEvaluated ("ForecastEvaluation"), ReplenishmentSuggested /
///     ReplenishmentApproved / ReplenishmentRejected /
///     ReplenishmentOrdered ("ReplenishmentSuggestion"), OtbBudgetSet /
///     OtbSpendingRecorded ("OtbBudget"), AssortmentListed /
///     AssortmentDelisted ("Assortment"). No event on any update or
///     delete — those are bookkeeping, not cross-service facts.
///   No idempotency keys anywhere in this service: no create carries one,
///     so there is no replay path and no IsReplay fact (unlike Finance's
///     CreateJournalEntry). A second forecast for the same SKU + store +
///     period and a second assortment for the same store + SKU are both
///     409s, not replays (with a 23505 race fallback in both handlers —
///     the fallback cannot be exercised by the in-memory fakes, which
///     never throw DbUpdateException, so it is not asserted here).
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. No Planning handler
///     mutates before its failure check, so no test asserts entity state
///     after a failed command — it asserts the failure result instead.
///     A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // Plans.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreatePlan_Succeeds_EmitsPlanCreated_WithRealId()
    {
        var world = new World();
        var storeId = Guid.NewGuid();

        var result = await world.CreatePlanHandler().Handle(
            new CreatePlanCommand(new CreatePlanRequest("SALES", "2026-12", storeId)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PlanType.Should().Be("SALES");
        result.Value.Period.Should().Be("2026-12");
        result.Value.StoreId.Should().Be(storeId);
        result.Value.Status.Should().Be(Plan.Draft);
        world.Plans.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Plan");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(PlanCreated));
        var evt = (PlanCreated)payload;
        evt.PlanId.Should().Be(result.Value.Id);
        evt.PlanType.Should().Be("SALES");
        evt.Period.Should().Be("2026-12");
        evt.StoreId.Should().Be(storeId);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePlan_InvalidPlanType_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreatePlanHandler().Handle(
            new CreatePlanCommand(new CreatePlanRequest("WEEKLY", "2026-12", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Plans.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlanById_Found_ReturnsPlan()
    {
        var world = new World();
        var plan = world.SeedPlan("OTB", "2026-12");

        var result = await world.GetPlanByIdHandler().Handle(
            new GetPlanByIdQuery(plan.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(plan.Id);
        result.Value.PlanType.Should().Be("OTB");
    }

    [Fact]
    public async Task GetPlanById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetPlanByIdHandler().Handle(
            new GetPlanByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPlans_Filters_ByTypePeriodStatusAndStore()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var sales = world.SeedPlan("SALES", "2026-12", storeId);
        world.SeedPlan("OTB", "2026-12", storeId);
        var approved = world.SeedPlan("SALES", "2027-01", storeId);
        approved.Approve();

        var byType = await world.ListPlansHandler().Handle(
            new ListPlansQuery(new PaginationParams(1, 20), "SALES", null, null, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListPlansHandler().Handle(
            new ListPlansQuery(new PaginationParams(1, 20), null, "2026-12", null, null),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(2);

        var byStatus = await world.ListPlansHandler().Handle(
            new ListPlansQuery(new PaginationParams(1, 20), null, null, "APPROVED", null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == approved.Id);

        var byStore = await world.ListPlansHandler().Handle(
            new ListPlansQuery(new PaginationParams(1, 20), null, null, null, Guid.NewGuid()),
            CancellationToken.None);
        byStore.Value!.Total.Should().Be(0);
        _ = sales;
    }

    [Fact]
    public async Task UpdatePlan_Draft_Succeeds()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");

        var result = await world.UpdatePlanHandler().Handle(
            new UpdatePlanCommand(plan.Id, new UpdatePlanRequest("2027-01", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2027-01");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdatePlan_Approved_ReturnsValidationFailure()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");
        plan.Approve();

        var result = await world.UpdatePlanHandler().Handle(
            new UpdatePlanCommand(plan.Id, new UpdatePlanRequest("2027-01", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        plan.Period.Should().Be("2026-12");
    }

    [Fact]
    public async Task UpdatePlan_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdatePlanHandler().Handle(
            new UpdatePlanCommand(Guid.NewGuid(), new UpdatePlanRequest("2027-01", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ApprovePlan_Draft_Succeeds_EmitsPlanApproved()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");

        var result = await world.ApprovePlanHandler().Handle(
            new ApprovePlanCommand(plan.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Plan.Approved);
        world.Outbox.Written.Should().ContainSingle();
        var (_, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateId.Should().Be(plan.Id);
        eventType.Should().Be(nameof(PlanApproved));
        ((PlanApproved)payload).PlanId.Should().Be(plan.Id);
    }

    [Fact]
    public async Task ApprovePlan_AlreadyApproved_ReturnsValidationFailure()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");
        plan.Approve();

        var result = await world.ApprovePlanHandler().Handle(
            new ApprovePlanCommand(plan.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ApprovePlan_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ApprovePlanHandler().Handle(
            new ApprovePlanCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeletePlan_Draft_Succeeds()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");

        var result = await world.DeletePlanHandler().Handle(
            new DeletePlanCommand(plan.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Plans.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeletePlan_Approved_ReturnsConflict()
    {
        var world = new World();
        var plan = world.SeedPlan("SALES", "2026-12");
        plan.Approve();

        var result = await world.DeletePlanHandler().Handle(
            new DeletePlanCommand(plan.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Plans.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeletePlan_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeletePlanHandler().Handle(
            new DeletePlanCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Forecasts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateForecast_Succeeds_EmitsForecastRecorded_WithRealId()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = await world.CreateForecastHandler().Handle(
            new CreateForecastCommand(new CreateForecastRequest(skuId, storeId, "2026-12", 120m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuId.Should().Be(skuId);
        result.Value.StoreId.Should().Be(storeId);
        result.Value.Period.Should().Be("2026-12");
        result.Value.ForecastQty.Should().Be(120m);
        result.Value.ActualQty.Should().BeNull();
        world.Forecasts.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Forecast");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ForecastRecorded));
        var evt = (ForecastRecorded)payload;
        evt.ForecastId.Should().Be(result.Value.Id);
        evt.SkuId.Should().Be(skuId);
        evt.StoreId.Should().Be(storeId);
        evt.ForecastQty.Should().Be(120m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateForecast_DuplicateSkuStorePeriod_ReturnsConflict()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedForecast(skuId, storeId, "2026-12", 100m);

        var duplicate = await world.CreateForecastHandler().Handle(
            new CreateForecastCommand(new CreateForecastRequest(skuId, storeId, "2026-12", 200m)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Forecasts.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateForecast_DifferentPeriod_Succeeds()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedForecast(skuId, storeId, "2026-12", 100m);

        var result = await world.CreateForecastHandler().Handle(
            new CreateForecastCommand(new CreateForecastRequest(skuId, storeId, "2027-01", 200m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Forecasts.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateForecast_NegativeQty_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateForecastHandler().Handle(
            new CreateForecastCommand(new CreateForecastRequest(Guid.NewGuid(), Guid.NewGuid(), "2026-12", -1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Forecasts.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetForecastById_Found_ReturnsForecast()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);

        var result = await world.GetForecastByIdHandler().Handle(
            new GetForecastByIdQuery(forecast.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(forecast.Id);
        result.Value.ForecastQty.Should().Be(100m);
    }

    [Fact]
    public async Task GetForecastById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetForecastByIdHandler().Handle(
            new GetForecastByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListForecasts_Filters_BySkuStoreAndPeriod()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedForecast(skuId, storeId, "2026-12", 100m);
        world.SeedForecast(Guid.NewGuid(), storeId, "2026-12", 50m);
        world.SeedForecast(skuId, Guid.NewGuid(), "2027-01", 80m);

        var bySku = await world.ListForecastsHandler().Handle(
            new ListForecastsQuery(new PaginationParams(1, 20), skuId, null, null),
            CancellationToken.None);
        bySku.Value!.Total.Should().Be(2);

        var byStore = await world.ListForecastsHandler().Handle(
            new ListForecastsQuery(new PaginationParams(1, 20), null, storeId, null),
            CancellationToken.None);
        byStore.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListForecastsHandler().Handle(
            new ListForecastsQuery(new PaginationParams(1, 20), null, null, "2027-01"),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task UpdateForecast_Succeeds()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);

        var result = await world.UpdateForecastHandler().Handle(
            new UpdateForecastCommand(forecast.Id, new UpdateForecastRequest(140m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ForecastQty.Should().Be(140m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateForecast_Evaluated_ReturnsValidationFailure()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        world.SeedEvaluation(forecast.Id, 4.5m, -2.0m);

        var result = await world.UpdateForecastHandler().Handle(
            new UpdateForecastCommand(forecast.Id, new UpdateForecastRequest(140m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        forecast.ForecastQty.Should().Be(100m);
    }

    [Fact]
    public async Task UpdateForecast_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateForecastHandler().Handle(
            new UpdateForecastCommand(Guid.NewGuid(), new UpdateForecastRequest(140m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RecordActualQty_Succeeds()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);

        var result = await world.RecordActualQtyHandler().Handle(
            new RecordActualQtyCommand(forecast.Id, new RecordActualQtyRequest(96m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ActualQty.Should().Be(96m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RecordActualQty_Null_ClearsToUnknown()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        forecast.RecordActualQty(96m);

        var result = await world.RecordActualQtyHandler().Handle(
            new RecordActualQtyCommand(forecast.Id, new RecordActualQtyRequest(null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ActualQty.Should().BeNull();
    }

    [Fact]
    public async Task RecordActualQty_Evaluated_ReturnsValidationFailure()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        world.SeedEvaluation(forecast.Id, 4.5m, -2.0m);

        var result = await world.RecordActualQtyHandler().Handle(
            new RecordActualQtyCommand(forecast.Id, new RecordActualQtyRequest(96m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        forecast.ActualQty.Should().BeNull();
    }

    [Fact]
    public async Task RecordActualQty_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RecordActualQtyHandler().Handle(
            new RecordActualQtyCommand(Guid.NewGuid(), new RecordActualQtyRequest(96m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteForecast_Succeeds()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);

        var result = await world.DeleteForecastHandler().Handle(
            new DeleteForecastCommand(forecast.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Forecasts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteForecast_Evaluated_ReturnsConflict()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        world.SeedEvaluation(forecast.Id, 4.5m, -2.0m);

        var result = await world.DeleteForecastHandler().Handle(
            new DeleteForecastCommand(forecast.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Forecasts.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteForecast_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteForecastHandler().Handle(
            new DeleteForecastCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Forecast evaluations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateForecastEvaluation_Succeeds_EmitsForecastEvaluated_WithRealId()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var forecast = world.SeedForecast(skuId, storeId, "2026-12", 100m);

        var result = await world.CreateForecastEvaluationHandler().Handle(
            new CreateForecastEvaluationCommand(
                new CreateForecastEvaluationRequest(forecast.Id, 4.5m, -2.0m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ForecastId.Should().Be(forecast.Id);
        result.Value.Wape.Should().Be(4.5m);
        result.Value.Bias.Should().Be(-2.0m);
        result.Value.EvaluatedAt.Should().NotBe(default);
        world.Evaluations.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ForecastEvaluation");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ForecastEvaluated));
        var evt = (ForecastEvaluated)payload;
        evt.ForecastEvaluationId.Should().Be(result.Value.Id);
        evt.ForecastId.Should().Be(forecast.Id);
        evt.SkuId.Should().Be(skuId);
        evt.StoreId.Should().Be(storeId);
        evt.Period.Should().Be("2026-12");
        evt.Wape.Should().Be(4.5m);
        evt.Bias.Should().Be(-2.0m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateForecastEvaluation_MissingForecast_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateForecastEvaluationHandler().Handle(
            new CreateForecastEvaluationCommand(
                new CreateForecastEvaluationRequest(Guid.NewGuid(), 4.5m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Evaluations.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateForecastEvaluation_NegativeWape_ReturnsValidationFailure()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);

        var result = await world.CreateForecastEvaluationHandler().Handle(
            new CreateForecastEvaluationCommand(
                new CreateForecastEvaluationRequest(forecast.Id, -0.1m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Evaluations.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetForecastEvaluationById_Found_ReturnsEvaluation()
    {
        var world = new World();
        var forecast = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        var evaluation = world.SeedEvaluation(forecast.Id, 4.5m, -2.0m);

        var result = await world.GetForecastEvaluationByIdHandler().Handle(
            new GetForecastEvaluationByIdQuery(evaluation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(evaluation.Id);
        result.Value.Wape.Should().Be(4.5m);
    }

    [Fact]
    public async Task GetForecastEvaluationById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetForecastEvaluationByIdHandler().Handle(
            new GetForecastEvaluationByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListForecastEvaluations_Filters_ByForecast()
    {
        var world = new World();
        var first = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m);
        var second = world.SeedForecast(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 50m);
        world.SeedEvaluation(first.Id, 4.5m, -2.0m);
        world.SeedEvaluation(second.Id, 10m, 5m);

        var byForecast = await world.ListForecastEvaluationsHandler().Handle(
            new ListForecastEvaluationsQuery(new PaginationParams(1, 20), first.Id),
            CancellationToken.None);
        byForecast.Value!.Total.Should().Be(1);
        byForecast.Value.Items.Should().ContainSingle(i => i.ForecastId == first.Id);

        var all = await world.ListForecastEvaluationsHandler().Handle(
            new ListForecastEvaluationsQuery(new PaginationParams(1, 20), null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);
    }

    // ------------------------------------------------------------------
    // Replenishment suggestions.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReplenishmentSuggestion_Succeeds_EmitsReplenishmentSuggested_WithRealId()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = await world.CreateReplenishmentSuggestionHandler().Handle(
            new CreateReplenishmentSuggestionCommand(
                new CreateReplenishmentSuggestionRequest(skuId, storeId, 50m, "Low stock")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuId.Should().Be(skuId);
        result.Value.StoreId.Should().Be(storeId);
        result.Value.SuggestedQty.Should().Be(50m);
        result.Value.Reason.Should().Be("Low stock");
        result.Value.Status.Should().Be(ReplenishmentSuggestion.Pending);
        world.Suggestions.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ReplenishmentSuggestion");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ReplenishmentSuggested));
        var evt = (ReplenishmentSuggested)payload;
        evt.ReplenishmentSuggestionId.Should().Be(result.Value.Id);
        evt.SuggestedQty.Should().Be(50m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateReplenishmentSuggestion_ZeroQty_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateReplenishmentSuggestionHandler().Handle(
            new CreateReplenishmentSuggestionCommand(
                new CreateReplenishmentSuggestionRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Suggestions.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetReplenishmentSuggestionById_Found_ReturnsSuggestion()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);

        var result = await world.GetReplenishmentSuggestionByIdHandler().Handle(
            new GetReplenishmentSuggestionByIdQuery(suggestion.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(suggestion.Id);
        result.Value.SuggestedQty.Should().Be(50m);
    }

    [Fact]
    public async Task GetReplenishmentSuggestionById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetReplenishmentSuggestionByIdHandler().Handle(
            new GetReplenishmentSuggestionByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListReplenishmentSuggestions_Filters_BySkuStoreAndStatus()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var pending = world.SeedSuggestion(skuId, storeId, 50m);
        world.SeedSuggestion(Guid.NewGuid(), storeId, 20m);
        var approved = world.SeedSuggestion(skuId, Guid.NewGuid(), 30m);
        approved.Approve(Guid.NewGuid());

        var bySku = await world.ListReplenishmentSuggestionsHandler().Handle(
            new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), skuId, null, null),
            CancellationToken.None);
        bySku.Value!.Total.Should().Be(2);

        var byStore = await world.ListReplenishmentSuggestionsHandler().Handle(
            new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), null, storeId, null),
            CancellationToken.None);
        byStore.Value!.Total.Should().Be(2);

        var byStatus = await world.ListReplenishmentSuggestionsHandler().Handle(
            new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), null, null, "APPROVED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == approved.Id);
        _ = pending;
    }

    [Fact]
    public async Task ApproveReplenishmentSuggestion_Pending_Succeeds_EmitsReplenishmentApproved()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);
        var approver = Guid.NewGuid();

        var result = await world.ApproveReplenishmentSuggestionHandler().Handle(
            new ApproveReplenishmentSuggestionCommand(suggestion.Id, approver),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ReplenishmentSuggestion.Approved);
        result.Value.ApprovedBy.Should().Be(approver);
        world.Outbox.Written.Should().ContainSingle();
        var (_, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateId.Should().Be(suggestion.Id);
        eventType.Should().Be(nameof(ReplenishmentApproved));
        ((ReplenishmentApproved)payload).ApprovedBy.Should().Be(approver);
    }

    [Fact]
    public async Task ApproveReplenishmentSuggestion_Rejected_ReturnsValidationFailure()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);
        suggestion.Reject();

        var result = await world.ApproveReplenishmentSuggestionHandler().Handle(
            new ApproveReplenishmentSuggestionCommand(suggestion.Id, Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ApproveReplenishmentSuggestion_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ApproveReplenishmentSuggestionHandler().Handle(
            new ApproveReplenishmentSuggestionCommand(Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RejectReplenishmentSuggestion_Pending_Succeeds_EmitsReplenishmentRejected()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);

        var result = await world.RejectReplenishmentSuggestionHandler().Handle(
            new RejectReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ReplenishmentSuggestion.Rejected);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ReplenishmentRejected));
    }

    [Fact]
    public async Task RejectReplenishmentSuggestion_Approved_ReturnsValidationFailure()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);
        suggestion.Approve(Guid.NewGuid());

        var result = await world.RejectReplenishmentSuggestionHandler().Handle(
            new RejectReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOrderedReplenishmentSuggestion_Approved_Succeeds_EmitsReplenishmentOrdered()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);
        suggestion.Approve(Guid.NewGuid());

        var result = await world.MarkOrderedReplenishmentSuggestionHandler().Handle(
            new MarkOrderedReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ReplenishmentSuggestion.Ordered);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ReplenishmentOrdered));
    }

    [Fact]
    public async Task MarkOrderedReplenishmentSuggestion_Pending_ReturnsValidationFailure()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);

        var result = await world.MarkOrderedReplenishmentSuggestionHandler().Handle(
            new MarkOrderedReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Pending);
    }

    [Fact]
    public async Task DeleteReplenishmentSuggestion_Pending_Succeeds()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);

        var result = await world.DeleteReplenishmentSuggestionHandler().Handle(
            new DeleteReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Suggestions.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteReplenishmentSuggestion_Approved_ReturnsConflict()
    {
        var world = new World();
        var suggestion = world.SeedSuggestion(Guid.NewGuid(), Guid.NewGuid(), 50m);
        suggestion.Approve(Guid.NewGuid());

        var result = await world.DeleteReplenishmentSuggestionHandler().Handle(
            new DeleteReplenishmentSuggestionCommand(suggestion.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Suggestions.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteReplenishmentSuggestion_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteReplenishmentSuggestionHandler().Handle(
            new DeleteReplenishmentSuggestionCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Assortments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateAssortment_Succeeds_EmitsAssortmentListed_WithRealId()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var effectiveFrom = new DateOnly(2026, 12, 1);

        var result = await world.CreateAssortmentHandler().Handle(
            new CreateAssortmentCommand(new CreateAssortmentRequest(storeId, skuId, effectiveFrom)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.StoreId.Should().Be(storeId);
        result.Value.SkuId.Should().Be(skuId);
        result.Value.Status.Should().Be(Assortment.Listed);
        result.Value.EffectiveFrom.Should().Be(effectiveFrom);
        world.Assortments.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Assortment");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(AssortmentListed));
        var evt = (AssortmentListed)payload;
        evt.AssortmentId.Should().Be(result.Value.Id);
        evt.StoreId.Should().Be(storeId);
        evt.SkuId.Should().Be(skuId);
        evt.EffectiveFrom.Should().Be(effectiveFrom);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateAssortment_DuplicateStoreAndSku_ReturnsConflict()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        world.SeedAssortment(storeId, skuId);

        var duplicate = await world.CreateAssortmentHandler().Handle(
            new CreateAssortmentCommand(
                new CreateAssortmentRequest(storeId, skuId, new DateOnly(2027, 1, 1))),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Assortments.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetAssortmentById_Found_ReturnsAssortment()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());

        var result = await world.GetAssortmentByIdHandler().Handle(
            new GetAssortmentByIdQuery(assortment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(assortment.Id);
        result.Value.Status.Should().Be(Assortment.Listed);
    }

    [Fact]
    public async Task GetAssortmentById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetAssortmentByIdHandler().Handle(
            new GetAssortmentByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListAssortments_Filters_ByStoreSkuAndStatus()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        world.SeedAssortment(storeId, skuId);
        world.SeedAssortment(storeId, Guid.NewGuid());
        var delisted = world.SeedAssortment(Guid.NewGuid(), skuId);
        delisted.Delist();

        var byStore = await world.ListAssortmentsHandler().Handle(
            new ListAssortmentsQuery(new PaginationParams(1, 20), storeId, null, null),
            CancellationToken.None);
        byStore.Value!.Total.Should().Be(2);

        var bySku = await world.ListAssortmentsHandler().Handle(
            new ListAssortmentsQuery(new PaginationParams(1, 20), null, skuId, null),
            CancellationToken.None);
        bySku.Value!.Total.Should().Be(2);

        var byStatus = await world.ListAssortmentsHandler().Handle(
            new ListAssortmentsQuery(new PaginationParams(1, 20), null, null, "DELISTED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items.Should().ContainSingle(i => i.Id == delisted.Id);
    }

    [Fact]
    public async Task UpdateAssortment_Succeeds()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());

        var result = await world.UpdateAssortmentHandler().Handle(
            new UpdateAssortmentCommand(assortment.Id,
                new UpdateAssortmentRequest(new DateOnly(2027, 1, 1))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EffectiveFrom.Should().Be(new DateOnly(2027, 1, 1));
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateAssortment_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateAssortmentHandler().Handle(
            new UpdateAssortmentCommand(Guid.NewGuid(),
                new UpdateAssortmentRequest(new DateOnly(2027, 1, 1))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DelistAssortment_Listed_Succeeds_EmitsAssortmentDelisted()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());

        var result = await world.DelistAssortmentHandler().Handle(
            new DelistAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Assortment.Delisted);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(AssortmentDelisted));
    }

    [Fact]
    public async Task DelistAssortment_AlreadyDelisted_ReturnsValidationFailure()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());
        assortment.Delist();

        var result = await world.DelistAssortmentHandler().Handle(
            new DelistAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RelistAssortment_Delisted_Succeeds_EmitsAssortmentListed()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());
        assortment.Delist();

        var result = await world.RelistAssortmentHandler().Handle(
            new RelistAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Assortment.Listed);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(AssortmentListed));
    }

    [Fact]
    public async Task RelistAssortment_Listed_ReturnsValidationFailure()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());

        var result = await world.RelistAssortmentHandler().Handle(
            new RelistAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteAssortment_Delisted_Succeeds()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());
        assortment.Delist();

        var result = await world.DeleteAssortmentHandler().Handle(
            new DeleteAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Assortments.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAssortment_Listed_ReturnsConflict()
    {
        var world = new World();
        var assortment = world.SeedAssortment(Guid.NewGuid(), Guid.NewGuid());

        var result = await world.DeleteAssortmentHandler().Handle(
            new DeleteAssortmentCommand(assortment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Assortments.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteAssortment_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteAssortmentHandler().Handle(
            new DeleteAssortmentCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // OTB budgets.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateOtbBudget_Succeeds_EmitsOtbBudgetSet_WithRealId()
    {
        var world = new World();
        var categoryId = Guid.NewGuid();

        var result = await world.CreateOtbBudgetHandler().Handle(
            new CreateOtbBudgetCommand(new CreateOtbBudgetRequest("2026-12", categoryId, 100000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-12");
        result.Value.CategoryId.Should().Be(categoryId);
        result.Value.BudgetAmount.Should().Be(100000m);
        result.Value.SpentAmount.Should().Be(0m);
        world.Budgets.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("OtbBudget");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(OtbBudgetSet));
        var evt = (OtbBudgetSet)payload;
        evt.OtbBudgetId.Should().Be(result.Value.Id);
        evt.Period.Should().Be("2026-12");
        evt.CategoryId.Should().Be(categoryId);
        evt.BudgetAmount.Should().Be(100000m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateOtbBudget_NegativeAmount_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateOtbBudgetHandler().Handle(
            new CreateOtbBudgetCommand(new CreateOtbBudgetRequest("2026-12", null, -1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Budgets.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetOtbBudgetById_Found_ReturnsBudget()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 100000m);

        var result = await world.GetOtbBudgetByIdHandler().Handle(
            new GetOtbBudgetByIdQuery(budget.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(budget.Id);
        result.Value.BudgetAmount.Should().Be(100000m);
    }

    [Fact]
    public async Task GetOtbBudgetById_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetOtbBudgetByIdHandler().Handle(
            new GetOtbBudgetByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListOtbBudgets_Filters_ByPeriodAndCategory()
    {
        var world = new World();
        var categoryId = Guid.NewGuid();
        world.SeedOtbBudget("2026-12", 100000m, categoryId);
        world.SeedOtbBudget("2026-12", 50000m);
        world.SeedOtbBudget("2027-01", 80000m, categoryId);

        var byPeriod = await world.ListOtbBudgetsHandler().Handle(
            new ListOtbBudgetsQuery(new PaginationParams(1, 20), "2026-12", null),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(2);

        var byCategory = await world.ListOtbBudgetsHandler().Handle(
            new ListOtbBudgetsQuery(new PaginationParams(1, 20), null, categoryId),
            CancellationToken.None);
        byCategory.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task UpdateOtbBudget_Succeeds_SpendingUntouched()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 100000m);
        budget.RecordSpending(20000m);
        var categoryId = Guid.NewGuid();

        var result = await world.UpdateOtbBudgetHandler().Handle(
            new UpdateOtbBudgetCommand(budget.Id, new UpdateOtbBudgetRequest(150000m, categoryId)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.BudgetAmount.Should().Be(150000m);
        result.Value.CategoryId.Should().Be(categoryId);
        result.Value.SpentAmount.Should().Be(20000m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateOtbBudget_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateOtbBudgetHandler().Handle(
            new UpdateOtbBudgetCommand(Guid.NewGuid(), new UpdateOtbBudgetRequest(150000m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RecordOtbSpending_Succeeds_EmitsOtbSpendingRecorded()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 100000m);

        var result = await world.RecordOtbSpendingHandler().Handle(
            new RecordOtbSpendingCommand(budget.Id, new RecordOtbSpendingRequest(20000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SpentAmount.Should().Be(20000m);
        world.Outbox.Written.Should().ContainSingle();
        var (_, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateId.Should().Be(budget.Id);
        eventType.Should().Be(nameof(OtbSpendingRecorded));
        var evt = (OtbSpendingRecorded)payload;
        evt.Amount.Should().Be(20000m);
        evt.SpentAmount.Should().Be(20000m);
    }

    [Fact]
    public async Task RecordOtbSpending_PastBudget_IsRecorded_NotRefused()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 10000m);

        var result = await world.RecordOtbSpendingHandler().Handle(
            new RecordOtbSpendingCommand(budget.Id, new RecordOtbSpendingRequest(25000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SpentAmount.Should().Be(25000m);
    }

    [Fact]
    public async Task RecordOtbSpending_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RecordOtbSpendingHandler().Handle(
            new RecordOtbSpendingCommand(Guid.NewGuid(), new RecordOtbSpendingRequest(1000m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteOtbBudget_NoSpending_Succeeds()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 100000m);

        var result = await world.DeleteOtbBudgetHandler().Handle(
            new DeleteOtbBudgetCommand(budget.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Budgets.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteOtbBudget_WithSpending_ReturnsConflict()
    {
        var world = new World();
        var budget = world.SeedOtbBudget("2026-12", 100000m);
        budget.RecordSpending(1000m);

        var result = await world.DeleteOtbBudgetHandler().Handle(
            new DeleteOtbBudgetCommand(budget.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Budgets.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteOtbBudget_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteOtbBudgetHandler().Handle(
            new DeleteOtbBudgetCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- world -------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakePlanRepository Plans { get; }
        public FakeForecastRepository Forecasts { get; }
        public FakeForecastEvaluationRepository Evaluations { get; }
        public FakeReplenishmentSuggestionRepository Suggestions { get; }
        public FakeOtbBudgetRepository Budgets { get; }
        public FakeAssortmentRepository Assortments { get; }

        public World()
        {
            Plans = new FakePlanRepository(Db.Plans);
            Forecasts = new FakeForecastRepository(Db.Forecasts);
            Evaluations = new FakeForecastEvaluationRepository(Db.Evaluations);
            Suggestions = new FakeReplenishmentSuggestionRepository(Db.Suggestions);
            Budgets = new FakeOtbBudgetRepository(Db.Budgets);
            Assortments = new FakeAssortmentRepository(Db.Assortments);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Plans.Flush);
            Uow.RegisterFlush(Forecasts.Flush);
            Uow.RegisterFlush(Evaluations.Flush);
            Uow.RegisterFlush(Suggestions.Flush);
            Uow.RegisterFlush(Budgets.Flush);
            Uow.RegisterFlush(Assortments.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- seeds ---------------------------------------------------------

        public Plan SeedPlan(string planType, string period, Guid? storeId = null)
        {
            var plan = Plan.Create(planType, period, storeId).Value!;
            Plans.Seed(plan);
            return plan;
        }

        public Forecast SeedForecast(Guid skuId, Guid storeId, string period,
            decimal forecastQty)
        {
            var forecast = Forecast.Create(skuId, storeId, period, forecastQty).Value!;
            Forecasts.Seed(forecast);
            return forecast;
        }

        public ForecastEvaluation SeedEvaluation(Guid forecastId, decimal wape, decimal bias)
        {
            var evaluation = ForecastEvaluation.Create(forecastId, wape, bias).Value!;
            Evaluations.Seed(evaluation);
            return evaluation;
        }

        public ReplenishmentSuggestion SeedSuggestion(Guid skuId, Guid storeId,
            decimal suggestedQty)
        {
            var suggestion = ReplenishmentSuggestion.Create(skuId, storeId, suggestedQty, null).Value!;
            Suggestions.Seed(suggestion);
            return suggestion;
        }

        public OtbBudget SeedOtbBudget(string period, decimal budgetAmount,
            Guid? categoryId = null)
        {
            var budget = OtbBudget.Create(period, categoryId, budgetAmount).Value!;
            Budgets.Seed(budget);
            return budget;
        }

        public Assortment SeedAssortment(Guid storeId, Guid skuId)
        {
            var assortment = Assortment.Create(storeId, skuId, new DateOnly(2026, 12, 1)).Value!;
            Assortments.Seed(assortment);
            return assortment;
        }

        // -- handler factories -------------------------------------------

        public CreatePlanCommandHandler CreatePlanHandler() =>
            new(Plans, Uow, Outbox, Tenant);
        public UpdatePlanCommandHandler UpdatePlanHandler() =>
            new(Plans, Uow);
        public ApprovePlanCommandHandler ApprovePlanHandler() =>
            new(Plans, Uow, Outbox, Tenant);
        public DeletePlanCommandHandler DeletePlanHandler() =>
            new(Plans, Uow);
        public GetPlanByIdQueryHandler GetPlanByIdHandler() =>
            new(Plans);
        public ListPlansQueryHandler ListPlansHandler() =>
            new(Plans);

        public CreateForecastCommandHandler CreateForecastHandler() =>
            new(Forecasts, Uow, Outbox, Tenant);
        public UpdateForecastCommandHandler UpdateForecastHandler() =>
            new(Forecasts, Evaluations, Uow);
        public RecordActualQtyCommandHandler RecordActualQtyHandler() =>
            new(Forecasts, Evaluations, Uow);
        public DeleteForecastCommandHandler DeleteForecastHandler() =>
            new(Forecasts, Evaluations, Uow);
        public GetForecastByIdQueryHandler GetForecastByIdHandler() =>
            new(Forecasts);
        public ListForecastsQueryHandler ListForecastsHandler() =>
            new(Forecasts);

        public CreateForecastEvaluationCommandHandler CreateForecastEvaluationHandler() =>
            new(Forecasts, Evaluations, Uow, Outbox, Tenant);
        public GetForecastEvaluationByIdQueryHandler GetForecastEvaluationByIdHandler() =>
            new(Evaluations);
        public ListForecastEvaluationsQueryHandler ListForecastEvaluationsHandler() =>
            new(Evaluations);

        public CreateReplenishmentSuggestionCommandHandler CreateReplenishmentSuggestionHandler() =>
            new(Suggestions, Uow, Outbox, Tenant);
        public ApproveReplenishmentSuggestionCommandHandler ApproveReplenishmentSuggestionHandler() =>
            new(Suggestions, Uow, Outbox, Tenant);
        public RejectReplenishmentSuggestionCommandHandler RejectReplenishmentSuggestionHandler() =>
            new(Suggestions, Uow, Outbox, Tenant);
        public MarkOrderedReplenishmentSuggestionCommandHandler MarkOrderedReplenishmentSuggestionHandler() =>
            new(Suggestions, Uow, Outbox, Tenant);
        public DeleteReplenishmentSuggestionCommandHandler DeleteReplenishmentSuggestionHandler() =>
            new(Suggestions, Uow);
        public GetReplenishmentSuggestionByIdQueryHandler GetReplenishmentSuggestionByIdHandler() =>
            new(Suggestions);
        public ListReplenishmentSuggestionsQueryHandler ListReplenishmentSuggestionsHandler() =>
            new(Suggestions);

        public CreateAssortmentCommandHandler CreateAssortmentHandler() =>
            new(Assortments, Uow, Outbox, Tenant);
        public UpdateAssortmentCommandHandler UpdateAssortmentHandler() =>
            new(Assortments, Uow);
        public DelistAssortmentCommandHandler DelistAssortmentHandler() =>
            new(Assortments, Uow, Outbox, Tenant);
        public RelistAssortmentCommandHandler RelistAssortmentHandler() =>
            new(Assortments, Uow, Outbox, Tenant);
        public DeleteAssortmentCommandHandler DeleteAssortmentHandler() =>
            new(Assortments, Uow);
        public GetAssortmentByIdQueryHandler GetAssortmentByIdHandler() =>
            new(Assortments);
        public ListAssortmentsQueryHandler ListAssortmentsHandler() =>
            new(Assortments);

        public CreateOtbBudgetCommandHandler CreateOtbBudgetHandler() =>
            new(Budgets, Uow, Outbox, Tenant);
        public UpdateOtbBudgetCommandHandler UpdateOtbBudgetHandler() =>
            new(Budgets, Uow);
        public RecordOtbSpendingCommandHandler RecordOtbSpendingHandler() =>
            new(Budgets, Uow, Outbox, Tenant);
        public DeleteOtbBudgetCommandHandler DeleteOtbBudgetHandler() =>
            new(Budgets, Uow);
        public GetOtbBudgetByIdQueryHandler GetOtbBudgetByIdHandler() =>
            new(Budgets);
        public ListOtbBudgetsQueryHandler ListOtbBudgetsHandler() =>
            new(Budgets);
    }
}

internal sealed class FakeDatabase
{
    public List<Plan> Plans { get; } = new();
    public List<Forecast> Forecasts { get; } = new();
    public List<ForecastEvaluation> Evaluations { get; } = new();
    public List<ReplenishmentSuggestion> Suggestions { get; } = new();
    public List<OtbBudget> Budgets { get; } = new();
    public List<Assortment> Assortments { get; } = new();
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
/// in-memory repository typed to that aggregate's interface.
/// </summary>
internal sealed class FakePlanRepository : InMemoryRepository<Plan>,
    IPlanRepository
{
    public FakePlanRepository(List<Plan> store) : base(store)
    {
    }
}

internal sealed class FakeForecastRepository : InMemoryRepository<Forecast>,
    IForecastRepository
{
    public FakeForecastRepository(List<Forecast> store) : base(store)
    {
    }
}

internal sealed class FakeForecastEvaluationRepository : InMemoryRepository<ForecastEvaluation>,
    IForecastEvaluationRepository
{
    public FakeForecastEvaluationRepository(List<ForecastEvaluation> store) : base(store)
    {
    }
}

internal sealed class FakeReplenishmentSuggestionRepository : InMemoryRepository<ReplenishmentSuggestion>,
    IReplenishmentSuggestionRepository
{
    public FakeReplenishmentSuggestionRepository(List<ReplenishmentSuggestion> store) : base(store)
    {
    }
}

internal sealed class FakeReplenishmentParameterRepository : InMemoryRepository<ReplenishmentParameter>,
    IReplenishmentParameterRepository
{
    public FakeReplenishmentParameterRepository(List<ReplenishmentParameter> store) : base(store) { }
}
internal sealed class FakeOtbBudgetRepository : InMemoryRepository<OtbBudget>,
    IOtbBudgetRepository
{
    public FakeOtbBudgetRepository(List<OtbBudget> store) : base(store)
    {
    }
}

internal sealed class FakeAssortmentRepository : InMemoryRepository<Assortment>,
    IAssortmentRepository
{
    public FakeAssortmentRepository(List<Assortment> store) : base(store)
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

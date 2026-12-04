using Anaya.Planning.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>
/// Domain tests for the Planning service: every entity factory (valid +
/// each validation failure), the Id-fix proof (the outbox aggregate id
/// must equal the entity id, because the id is assigned in the private
/// constructor), and the lifecycles — plan DRAFT → APPROVED (an approved
/// plan is never edited or deleted), forecast quantities recorded by the
/// caller with actuals recorded as sales become known (a forecast that
/// has been evaluated is a measured record and is no longer edited — the
/// guard lives in the handlers, which can see the evaluations), forecast
/// evaluation append-only per K47 (WAPE never negative, Bias signed; the
/// caller computes the measures), replenishment suggestion PENDING →
/// APPROVED / REJECTED → ORDERED (a person approves or rejects; approval
/// never orders stock by itself), OTB budget as a planning figure only
/// (no cap enforced — spending past the budget is recorded, not refused),
/// assortment LISTED ⇄ DELISTED (delisting is a status change, not a
/// delete — a LISTED assortment is never deleted outright).
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // Plan.
    // ------------------------------------------------------------------

    [Fact]
    public void Plan_Create_Sales_Succeeds_AsDraft()
    {
        var result = Plan.Create(Plan.Sales, "2026-12", null);

        result.IsSuccess.Should().BeTrue();
        var plan = result.Value!;
        plan.Id.Should().NotBe(Guid.Empty);
        plan.PlanType.Should().Be("SALES");
        plan.Period.Should().Be("2026-12");
        plan.StoreId.Should().BeNull();
        plan.Status.Should().Be(Plan.Draft);
    }

    [Fact]
    public void Plan_Create_OtbAndAssortment_Succeeds()
    {
        Plan.Create(Plan.Otb, "2026-12", Guid.NewGuid()).Value!.PlanType
            .Should().Be("OTB");
        Plan.Create(Plan.Assortment, "2026-12", Guid.NewGuid()).Value!.PlanType
            .Should().Be("ASSORTMENT");
    }

    [Fact]
    public void Plan_Create_InvalidPlanType_Fails()
    {
        Plan.Create("WEEKLY", "2026-12", null).IsFailure.Should().BeTrue();
        Plan.Create("", "2026-12", null).IsFailure.Should().BeTrue();
        Plan.Create("sales", "2026-12", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Plan_Create_EmptyPeriod_Fails()
    {
        Plan.Create(Plan.Sales, "", null).IsFailure.Should().BeTrue();
        Plan.Create(Plan.Sales, "   ", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Plan_Create_TrimsPeriod()
    {
        var result = Plan.Create(Plan.Sales, " 2026-12 ", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-12");
    }

    [Fact]
    public void Plan_Create_TwoPlans_HaveDistinctIds()
    {
        var first = Plan.Create(Plan.Sales, "2026-12", null).Value!;
        var second = Plan.Create(Plan.Sales, "2026-12", null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void Plan_Update_Draft_Succeeds()
    {
        var plan = Plan.Create(Plan.Sales, "2026-12", null).Value!;
        var storeId = Guid.NewGuid();

        var updated = plan.Update("2027-01", storeId);

        updated.IsSuccess.Should().BeTrue();
        plan.Period.Should().Be("2027-01");
        plan.StoreId.Should().Be(storeId);
    }

    [Fact]
    public void Plan_Update_Approved_Fails()
    {
        var plan = Plan.Create(Plan.Sales, "2026-12", null).Value!;
        plan.Approve();

        plan.Update("2027-01", null).IsFailure.Should().BeTrue();
        plan.Period.Should().Be("2026-12");
    }

    [Fact]
    public void Plan_Update_EmptyPeriod_Fails()
    {
        var plan = Plan.Create(Plan.Sales, "2026-12", null).Value!;

        plan.Update("", null).IsFailure.Should().BeTrue();
        plan.Period.Should().Be("2026-12");
    }

    [Fact]
    public void Plan_Approve_Draft_Succeeds()
    {
        var plan = Plan.Create(Plan.Otb, "2026-12", null).Value!;

        var approved = plan.Approve();

        approved.IsSuccess.Should().BeTrue();
        plan.Status.Should().Be(Plan.Approved);
    }

    [Fact]
    public void Plan_Approve_Twice_Fails()
    {
        var plan = Plan.Create(Plan.Sales, "2026-12", null).Value!;
        plan.Approve();

        plan.Approve().IsFailure.Should().BeTrue();
        plan.Status.Should().Be(Plan.Approved);
    }

    // ------------------------------------------------------------------
    // Forecast.
    // ------------------------------------------------------------------

    [Fact]
    public void Forecast_Create_Succeeds()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = Forecast.Create(skuId, storeId, "2026-12", 120m);

        result.IsSuccess.Should().BeTrue();
        var forecast = result.Value!;
        forecast.Id.Should().NotBe(Guid.Empty);
        forecast.SkuId.Should().Be(skuId);
        forecast.StoreId.Should().Be(storeId);
        forecast.Period.Should().Be("2026-12");
        forecast.ForecastQty.Should().Be(120m);
        forecast.ActualQty.Should().BeNull();
    }

    [Fact]
    public void Forecast_Create_ZeroQty_Succeeds()
    {
        var result = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ForecastQty.Should().Be(0m);
    }

    [Fact]
    public void Forecast_Create_EmptySkuId_Fails()
    {
        Forecast.Create(Guid.Empty, Guid.NewGuid(), "2026-12", 10m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Forecast_Create_EmptyStoreId_Fails()
    {
        Forecast.Create(Guid.NewGuid(), Guid.Empty, "2026-12", 10m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Forecast_Create_EmptyPeriod_Fails()
    {
        Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "", 10m)
            .IsFailure.Should().BeTrue();
        Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "   ", 10m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Forecast_Create_NegativeQty_Fails()
    {
        Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", -1m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Forecast_Create_TrimsPeriod()
    {
        var result = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), " 2026-12 ", 10m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-12");
    }

    [Fact]
    public void Forecast_UpdateForecastQty_Succeeds()
    {
        var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m).Value!;

        var updated = forecast.UpdateForecastQty(140m);

        updated.IsSuccess.Should().BeTrue();
        forecast.ForecastQty.Should().Be(140m);
    }

    [Fact]
    public void Forecast_UpdateForecastQty_Negative_Fails()
    {
        var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m).Value!;

        forecast.UpdateForecastQty(-5m).IsFailure.Should().BeTrue();
        forecast.ForecastQty.Should().Be(100m);
    }

    [Fact]
    public void Forecast_RecordActualQty_Succeeds()
    {
        var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m).Value!;

        var recorded = forecast.RecordActualQty(96m);

        recorded.IsSuccess.Should().BeTrue();
        forecast.ActualQty.Should().Be(96m);
    }

    [Fact]
    public void Forecast_RecordActualQty_Null_ClearsToUnknown()
    {
        var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m).Value!;
        forecast.RecordActualQty(96m);

        var recorded = forecast.RecordActualQty(null);

        recorded.IsSuccess.Should().BeTrue();
        forecast.ActualQty.Should().BeNull();
    }

    [Fact]
    public void Forecast_RecordActualQty_Negative_Fails()
    {
        var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 100m).Value!;

        forecast.RecordActualQty(-1m).IsFailure.Should().BeTrue();
        forecast.ActualQty.Should().BeNull();
    }

    // ------------------------------------------------------------------
    // ForecastEvaluation.
    // ------------------------------------------------------------------

    [Fact]
    public void ForecastEvaluation_Create_Succeeds_StampsEvaluatedAt()
    {
        var forecastId = Guid.NewGuid();

        var result = ForecastEvaluation.Create(forecastId, 4.5m, -2.0m);

        result.IsSuccess.Should().BeTrue();
        var evaluation = result.Value!;
        evaluation.Id.Should().NotBe(Guid.Empty);
        evaluation.ForecastId.Should().Be(forecastId);
        evaluation.Wape.Should().Be(4.5m);
        evaluation.Bias.Should().Be(-2.0m);
        evaluation.EvaluatedAt.Should().NotBe(default);
    }

    [Fact]
    public void ForecastEvaluation_Create_NegativeBias_Succeeds_BiasIsSigned()
    {
        var result = ForecastEvaluation.Create(Guid.NewGuid(), 0m, -100m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bias.Should().Be(-100m);
    }

    [Fact]
    public void ForecastEvaluation_Create_ZeroWape_Succeeds()
    {
        var result = ForecastEvaluation.Create(Guid.NewGuid(), 0m, 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Wape.Should().Be(0m);
    }

    [Fact]
    public void ForecastEvaluation_Create_EmptyForecastId_Fails()
    {
        ForecastEvaluation.Create(Guid.Empty, 4.5m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ForecastEvaluation_Create_NegativeWape_Fails()
    {
        // K47: WAPE is built from absolute errors, so it is never negative.
        ForecastEvaluation.Create(Guid.NewGuid(), -0.1m, 0m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // ReplenishmentSuggestion.
    // ------------------------------------------------------------------

    [Fact]
    public void ReplenishmentSuggestion_Create_Succeeds_AsPending()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = ReplenishmentSuggestion.Create(skuId, storeId, 50m, "Low stock");

        result.IsSuccess.Should().BeTrue();
        var suggestion = result.Value!;
        suggestion.Id.Should().NotBe(Guid.Empty);
        suggestion.SkuId.Should().Be(skuId);
        suggestion.StoreId.Should().Be(storeId);
        suggestion.SuggestedQty.Should().Be(50m);
        suggestion.Reason.Should().Be("Low stock");
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Pending);
        suggestion.ApprovedBy.Should().BeNull();
    }

    [Fact]
    public void ReplenishmentSuggestion_Create_BlankReason_NormalizedToNull()
    {
        var result = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, "   ");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Reason.Should().BeNull();
    }

    [Fact]
    public void ReplenishmentSuggestion_Create_TrimsReason()
    {
        var result = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, " Low stock ");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Reason.Should().Be("Low stock");
    }

    [Fact]
    public void ReplenishmentSuggestion_Create_EmptySkuId_Fails()
    {
        ReplenishmentSuggestion.Create(Guid.Empty, Guid.NewGuid(), 10m, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReplenishmentSuggestion_Create_EmptyStoreId_Fails()
    {
        ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.Empty, 10m, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReplenishmentSuggestion_Create_ZeroOrNegativeQty_Fails()
    {
        ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, null)
            .IsFailure.Should().BeTrue();
        ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), -5m, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReplenishmentSuggestion_Approve_Pending_Succeeds_RecordsApprover()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;
        var approver = Guid.NewGuid();

        var approved = suggestion.Approve(approver);

        approved.IsSuccess.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Approved);
        suggestion.ApprovedBy.Should().Be(approver);
    }

    [Fact]
    public void ReplenishmentSuggestion_Approve_NonPending_Fails()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;
        suggestion.Approve(Guid.NewGuid());

        suggestion.Approve(Guid.NewGuid()).IsFailure.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Approved);
    }

    [Fact]
    public void ReplenishmentSuggestion_Approve_EmptyApprover_Fails()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;

        suggestion.Approve(Guid.Empty).IsFailure.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Pending);
    }

    [Fact]
    public void ReplenishmentSuggestion_Reject_Pending_Succeeds()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;

        var rejected = suggestion.Reject();

        rejected.IsSuccess.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Rejected);
    }

    [Fact]
    public void ReplenishmentSuggestion_Reject_Approved_Fails()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;
        suggestion.Approve(Guid.NewGuid());

        suggestion.Reject().IsFailure.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Approved);
    }

    [Fact]
    public void ReplenishmentSuggestion_MarkOrdered_Approved_Succeeds()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;
        suggestion.Approve(Guid.NewGuid());

        var ordered = suggestion.MarkOrdered();

        ordered.IsSuccess.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Ordered);
    }

    [Fact]
    public void ReplenishmentSuggestion_MarkOrdered_Pending_Fails()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;

        suggestion.MarkOrdered().IsFailure.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Pending);
    }

    [Fact]
    public void ReplenishmentSuggestion_MarkOrdered_Rejected_Fails()
    {
        var suggestion = ReplenishmentSuggestion.Create(Guid.NewGuid(), Guid.NewGuid(), 50m, null).Value!;
        suggestion.Reject();

        suggestion.MarkOrdered().IsFailure.Should().BeTrue();
        suggestion.Status.Should().Be(ReplenishmentSuggestion.Rejected);
    }

    // ------------------------------------------------------------------
    // OtbBudget.
    // ------------------------------------------------------------------

    [Fact]
    public void OtbBudget_Create_Succeeds_WithZeroSpent()
    {
        var categoryId = Guid.NewGuid();

        var result = OtbBudget.Create("2026-12", categoryId, 100000m);

        result.IsSuccess.Should().BeTrue();
        var budget = result.Value!;
        budget.Id.Should().NotBe(Guid.Empty);
        budget.Period.Should().Be("2026-12");
        budget.CategoryId.Should().Be(categoryId);
        budget.BudgetAmount.Should().Be(100000m);
        budget.SpentAmount.Should().Be(0m);
    }

    [Fact]
    public void OtbBudget_Create_WithoutCategory_Succeeds()
    {
        var result = OtbBudget.Create("2026-12", null, 50000m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CategoryId.Should().BeNull();
    }

    [Fact]
    public void OtbBudget_Create_EmptyPeriod_Fails()
    {
        OtbBudget.Create("", null, 100m).IsFailure.Should().BeTrue();
        OtbBudget.Create("   ", null, 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OtbBudget_Create_NegativeAmount_Fails()
    {
        OtbBudget.Create("2026-12", null, -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OtbBudget_Create_TrimsPeriod()
    {
        var result = OtbBudget.Create(" 2026-12 ", null, 100m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-12");
    }

    [Fact]
    public void OtbBudget_Update_Succeeds_SpendingUntouched()
    {
        var budget = OtbBudget.Create("2026-12", null, 100000m).Value!;
        budget.RecordSpending(20000m);
        var categoryId = Guid.NewGuid();

        var updated = budget.Update(150000m, categoryId);

        updated.IsSuccess.Should().BeTrue();
        budget.BudgetAmount.Should().Be(150000m);
        budget.CategoryId.Should().Be(categoryId);
        budget.SpentAmount.Should().Be(20000m);
    }

    [Fact]
    public void OtbBudget_Update_NegativeAmount_Fails()
    {
        var budget = OtbBudget.Create("2026-12", null, 100000m).Value!;

        budget.Update(-1m, null).IsFailure.Should().BeTrue();
        budget.BudgetAmount.Should().Be(100000m);
    }

    [Fact]
    public void OtbBudget_RecordSpending_Accumulates()
    {
        var budget = OtbBudget.Create("2026-12", null, 100000m).Value!;

        budget.RecordSpending(20000m).IsSuccess.Should().BeTrue();
        budget.RecordSpending(15000m).IsSuccess.Should().BeTrue();

        budget.SpentAmount.Should().Be(35000m);
    }

    [Fact]
    public void OtbBudget_RecordSpending_PastBudget_IsRecorded_NotRefused()
    {
        // A budget is a planning figure only: the DDL carries no cap, so
        // spending past the budget is recorded, not refused.
        var budget = OtbBudget.Create("2026-12", null, 10000m).Value!;

        var recorded = budget.RecordSpending(25000m);

        recorded.IsSuccess.Should().BeTrue();
        budget.SpentAmount.Should().Be(25000m);
    }

    [Fact]
    public void OtbBudget_RecordSpending_Negative_Fails()
    {
        var budget = OtbBudget.Create("2026-12", null, 100000m).Value!;

        budget.RecordSpending(-1m).IsFailure.Should().BeTrue();
        budget.SpentAmount.Should().Be(0m);
    }

    // ------------------------------------------------------------------
    // Assortment.
    // ------------------------------------------------------------------

    [Fact]
    public void Assortment_Create_Succeeds_AsListed()
    {
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var effectiveFrom = new DateOnly(2026, 12, 1);

        var result = Assortment.Create(storeId, skuId, effectiveFrom);

        result.IsSuccess.Should().BeTrue();
        var assortment = result.Value!;
        assortment.Id.Should().NotBe(Guid.Empty);
        assortment.StoreId.Should().Be(storeId);
        assortment.SkuId.Should().Be(skuId);
        assortment.Status.Should().Be(Assortment.Listed);
        assortment.EffectiveFrom.Should().Be(effectiveFrom);
    }

    [Fact]
    public void Assortment_Create_EmptyStoreId_Fails()
    {
        Assortment.Create(Guid.Empty, Guid.NewGuid(), new DateOnly(2026, 12, 1))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Assortment_Create_EmptySkuId_Fails()
    {
        Assortment.Create(Guid.NewGuid(), Guid.Empty, new DateOnly(2026, 12, 1))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Assortment_UpdateEffectiveFrom_Succeeds()
    {
        var assortment = Assortment.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1)).Value!;

        var updated = assortment.UpdateEffectiveFrom(new DateOnly(2027, 1, 1));

        updated.IsSuccess.Should().BeTrue();
        assortment.EffectiveFrom.Should().Be(new DateOnly(2027, 1, 1));
    }

    [Fact]
    public void Assortment_Delist_Listed_Succeeds()
    {
        var assortment = Assortment.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1)).Value!;

        var delisted = assortment.Delist();

        delisted.IsSuccess.Should().BeTrue();
        assortment.Status.Should().Be(Assortment.Delisted);
    }

    [Fact]
    public void Assortment_Delist_Twice_Fails()
    {
        var assortment = Assortment.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1)).Value!;
        assortment.Delist();

        assortment.Delist().IsFailure.Should().BeTrue();
        assortment.Status.Should().Be(Assortment.Delisted);
    }

    [Fact]
    public void Assortment_Relist_Delisted_Succeeds()
    {
        var assortment = Assortment.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1)).Value!;
        assortment.Delist();

        var relisted = assortment.Relist();

        relisted.IsSuccess.Should().BeTrue();
        assortment.Status.Should().Be(Assortment.Listed);
    }

    [Fact]
    public void Assortment_Relist_Listed_Fails()
    {
        var assortment = Assortment.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1)).Value!;

        assortment.Relist().IsFailure.Should().BeTrue();
        assortment.Status.Should().Be(Assortment.Listed);
    }
}

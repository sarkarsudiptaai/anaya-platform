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
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>
/// One valid + one invalid case per validator (23 commands + 12 queries =
/// 35). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients. Paging rules report
/// "Paging.Page" / "Paging.PageSize".
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreatePlanRequest ValidPlanRequest() =>
        new("SALES", "2026-12", Guid.NewGuid());

    private static CreateForecastRequest ValidForecastRequest() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 120m);

    private static CreateForecastEvaluationRequest ValidEvaluationRequest() =>
        new(Guid.NewGuid(), 4.5m, -2.0m);

    private static CreateReplenishmentSuggestionRequest ValidSuggestionRequest() =>
        new(Guid.NewGuid(), Guid.NewGuid(), 50m, "Low stock");

    private static CreateAssortmentRequest ValidAssortmentRequest() =>
        new(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1));

    private static CreateOtbBudgetRequest ValidOtbBudgetRequest() =>
        new("2026-12", Guid.NewGuid(), 100000m);

    // ------------------------------------------------------------------
    // Plan commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreatePlan_Valid_And_Invalid()
    {
        var validator = new CreatePlanCommandValidator();
        Valid(validator, new CreatePlanCommand(ValidPlanRequest()));

        Invalid(validator, new CreatePlanCommand(ValidPlanRequest() with
            { PlanType = "" }), "Request.PlanType");
        Invalid(validator, new CreatePlanCommand(ValidPlanRequest() with
            { PlanType = new string('P', 33) }), "Request.PlanType");
        Invalid(validator, new CreatePlanCommand(ValidPlanRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreatePlanCommand(ValidPlanRequest() with
            { Period = new string('P', 33) }), "Request.Period");
        Invalid(validator, new CreatePlanCommand(ValidPlanRequest() with
            { StoreId = Guid.Empty }), "Request.StoreId");
    }

    [Fact]
    public void UpdatePlan_Valid_And_Invalid()
    {
        var validator = new UpdatePlanCommandValidator();
        Valid(validator, new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("2027-01", null)));

        Invalid(validator, new UpdatePlanCommand(Guid.Empty,
            new UpdatePlanRequest("2027-01", null)), "PlanId");
        Invalid(validator, new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("", null)), "Request.Period");
        Invalid(validator, new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest(new string('P', 33), null)), "Request.Period");
        Invalid(validator, new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("2027-01", Guid.Empty)), "Request.StoreId");
    }

    [Fact]
    public void ApprovePlan_Valid_And_Invalid()
    {
        var validator = new ApprovePlanCommandValidator();
        Valid(validator, new ApprovePlanCommand(Guid.NewGuid()));

        Invalid(validator, new ApprovePlanCommand(Guid.Empty), "PlanId");
    }

    [Fact]
    public void DeletePlan_Valid_And_Invalid()
    {
        var validator = new DeletePlanCommandValidator();
        Valid(validator, new DeletePlanCommand(Guid.NewGuid()));

        Invalid(validator, new DeletePlanCommand(Guid.Empty), "PlanId");
    }

    // ------------------------------------------------------------------
    // Forecast commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateForecast_Valid_And_Invalid()
    {
        var validator = new CreateForecastCommandValidator();
        Valid(validator, new CreateForecastCommand(ValidForecastRequest()));

        Invalid(validator, new CreateForecastCommand(ValidForecastRequest() with
            { SkuId = Guid.Empty }), "Request.SkuId");
        Invalid(validator, new CreateForecastCommand(ValidForecastRequest() with
            { StoreId = Guid.Empty }), "Request.StoreId");
        Invalid(validator, new CreateForecastCommand(ValidForecastRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreateForecastCommand(ValidForecastRequest() with
            { ForecastQty = -1m }), "Request.ForecastQty");
    }

    [Fact]
    public void UpdateForecast_Valid_And_Invalid()
    {
        var validator = new UpdateForecastCommandValidator();
        Valid(validator, new UpdateForecastCommand(Guid.NewGuid(),
            new UpdateForecastRequest(140m)));

        Invalid(validator, new UpdateForecastCommand(Guid.Empty,
            new UpdateForecastRequest(140m)), "ForecastId");
        Invalid(validator, new UpdateForecastCommand(Guid.NewGuid(),
            new UpdateForecastRequest(-1m)), "Request.ForecastQty");
    }

    [Fact]
    public void RecordActualQty_Valid_And_Invalid()
    {
        var validator = new RecordActualQtyCommandValidator();
        Valid(validator, new RecordActualQtyCommand(Guid.NewGuid(),
            new RecordActualQtyRequest(96m)));
        Valid(validator, new RecordActualQtyCommand(Guid.NewGuid(),
            new RecordActualQtyRequest(null)));

        Invalid(validator, new RecordActualQtyCommand(Guid.Empty,
            new RecordActualQtyRequest(96m)), "ForecastId");
        Invalid(validator, new RecordActualQtyCommand(Guid.NewGuid(),
            new RecordActualQtyRequest(-1m)), "Request.ActualQty");
    }

    [Fact]
    public void DeleteForecast_Valid_And_Invalid()
    {
        var validator = new DeleteForecastCommandValidator();
        Valid(validator, new DeleteForecastCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteForecastCommand(Guid.Empty), "ForecastId");
    }

    // ------------------------------------------------------------------
    // Forecast evaluation commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateForecastEvaluation_Valid_And_Invalid()
    {
        var validator = new CreateForecastEvaluationCommandValidator();
        Valid(validator, new CreateForecastEvaluationCommand(ValidEvaluationRequest()));

        Invalid(validator, new CreateForecastEvaluationCommand(ValidEvaluationRequest() with
            { ForecastId = Guid.Empty }), "Request.ForecastId");
        Invalid(validator, new CreateForecastEvaluationCommand(ValidEvaluationRequest() with
            { Wape = -0.1m }), "Request.Wape");
    }

    // ------------------------------------------------------------------
    // Replenishment suggestion commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReplenishmentSuggestion_Valid_And_Invalid()
    {
        var validator = new CreateReplenishmentSuggestionCommandValidator();
        Valid(validator, new CreateReplenishmentSuggestionCommand(ValidSuggestionRequest()));

        Invalid(validator, new CreateReplenishmentSuggestionCommand(ValidSuggestionRequest() with
            { SkuId = Guid.Empty }), "Request.SkuId");
        Invalid(validator, new CreateReplenishmentSuggestionCommand(ValidSuggestionRequest() with
            { StoreId = Guid.Empty }), "Request.StoreId");
        Invalid(validator, new CreateReplenishmentSuggestionCommand(ValidSuggestionRequest() with
            { SuggestedQty = 0m }), "Request.SuggestedQty");
    }

    [Fact]
    public void ApproveReplenishmentSuggestion_Valid_And_Invalid()
    {
        var validator = new ApproveReplenishmentSuggestionCommandValidator();
        Valid(validator, new ApproveReplenishmentSuggestionCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ApproveReplenishmentSuggestionCommand(Guid.Empty, Guid.NewGuid()),
            "ReplenishmentSuggestionId");
        Invalid(validator, new ApproveReplenishmentSuggestionCommand(Guid.NewGuid(), Guid.Empty),
            "ApprovedBy");
    }

    [Fact]
    public void RejectReplenishmentSuggestion_Valid_And_Invalid()
    {
        var validator = new RejectReplenishmentSuggestionCommandValidator();
        Valid(validator, new RejectReplenishmentSuggestionCommand(Guid.NewGuid()));

        Invalid(validator, new RejectReplenishmentSuggestionCommand(Guid.Empty),
            "ReplenishmentSuggestionId");
    }

    [Fact]
    public void MarkOrderedReplenishmentSuggestion_Valid_And_Invalid()
    {
        var validator = new MarkOrderedReplenishmentSuggestionCommandValidator();
        Valid(validator, new MarkOrderedReplenishmentSuggestionCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOrderedReplenishmentSuggestionCommand(Guid.Empty),
            "ReplenishmentSuggestionId");
    }

    [Fact]
    public void DeleteReplenishmentSuggestion_Valid_And_Invalid()
    {
        var validator = new DeleteReplenishmentSuggestionCommandValidator();
        Valid(validator, new DeleteReplenishmentSuggestionCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteReplenishmentSuggestionCommand(Guid.Empty),
            "ReplenishmentSuggestionId");
    }

    // ------------------------------------------------------------------
    // Assortment commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateAssortment_Valid_And_Invalid()
    {
        var validator = new CreateAssortmentCommandValidator();
        Valid(validator, new CreateAssortmentCommand(ValidAssortmentRequest()));

        Invalid(validator, new CreateAssortmentCommand(ValidAssortmentRequest() with
            { StoreId = Guid.Empty }), "Request.StoreId");
        Invalid(validator, new CreateAssortmentCommand(ValidAssortmentRequest() with
            { SkuId = Guid.Empty }), "Request.SkuId");
    }

    [Fact]
    public void UpdateAssortment_Valid_And_Invalid()
    {
        var validator = new UpdateAssortmentCommandValidator();
        Valid(validator, new UpdateAssortmentCommand(Guid.NewGuid(),
            new UpdateAssortmentRequest(new DateOnly(2027, 1, 1))));

        Invalid(validator, new UpdateAssortmentCommand(Guid.Empty,
            new UpdateAssortmentRequest(new DateOnly(2027, 1, 1))), "AssortmentId");
    }

    [Fact]
    public void DelistAssortment_Valid_And_Invalid()
    {
        var validator = new DelistAssortmentCommandValidator();
        Valid(validator, new DelistAssortmentCommand(Guid.NewGuid()));

        Invalid(validator, new DelistAssortmentCommand(Guid.Empty), "AssortmentId");
    }

    [Fact]
    public void RelistAssortment_Valid_And_Invalid()
    {
        var validator = new RelistAssortmentCommandValidator();
        Valid(validator, new RelistAssortmentCommand(Guid.NewGuid()));

        Invalid(validator, new RelistAssortmentCommand(Guid.Empty), "AssortmentId");
    }

    [Fact]
    public void DeleteAssortment_Valid_And_Invalid()
    {
        var validator = new DeleteAssortmentCommandValidator();
        Valid(validator, new DeleteAssortmentCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteAssortmentCommand(Guid.Empty), "AssortmentId");
    }

    // ------------------------------------------------------------------
    // OTB budget commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateOtbBudget_Valid_And_Invalid()
    {
        var validator = new CreateOtbBudgetCommandValidator();
        Valid(validator, new CreateOtbBudgetCommand(ValidOtbBudgetRequest()));

        Invalid(validator, new CreateOtbBudgetCommand(ValidOtbBudgetRequest() with
            { Period = "" }), "Request.Period");
        Invalid(validator, new CreateOtbBudgetCommand(ValidOtbBudgetRequest() with
            { Period = new string('P', 33) }), "Request.Period");
        Invalid(validator, new CreateOtbBudgetCommand(ValidOtbBudgetRequest() with
            { CategoryId = Guid.Empty }), "Request.CategoryId");
        Invalid(validator, new CreateOtbBudgetCommand(ValidOtbBudgetRequest() with
            { BudgetAmount = -1m }), "Request.BudgetAmount");
    }

    [Fact]
    public void UpdateOtbBudget_Valid_And_Invalid()
    {
        var validator = new UpdateOtbBudgetCommandValidator();
        Valid(validator, new UpdateOtbBudgetCommand(Guid.NewGuid(),
            new UpdateOtbBudgetRequest(150000m, null)));

        Invalid(validator, new UpdateOtbBudgetCommand(Guid.Empty,
            new UpdateOtbBudgetRequest(150000m, null)), "OtbBudgetId");
        Invalid(validator, new UpdateOtbBudgetCommand(Guid.NewGuid(),
            new UpdateOtbBudgetRequest(-1m, null)), "Request.BudgetAmount");
        Invalid(validator, new UpdateOtbBudgetCommand(Guid.NewGuid(),
            new UpdateOtbBudgetRequest(150000m, Guid.Empty)), "Request.CategoryId");
    }

    [Fact]
    public void RecordOtbSpending_Valid_And_Invalid()
    {
        var validator = new RecordOtbSpendingCommandValidator();
        Valid(validator, new RecordOtbSpendingCommand(Guid.NewGuid(),
            new RecordOtbSpendingRequest(20000m)));

        Invalid(validator, new RecordOtbSpendingCommand(Guid.Empty,
            new RecordOtbSpendingRequest(20000m)), "OtbBudgetId");
        Invalid(validator, new RecordOtbSpendingCommand(Guid.NewGuid(),
            new RecordOtbSpendingRequest(-1m)), "Request.Amount");
    }

    [Fact]
    public void DeleteOtbBudget_Valid_And_Invalid()
    {
        var validator = new DeleteOtbBudgetCommandValidator();
        Valid(validator, new DeleteOtbBudgetCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteOtbBudgetCommand(Guid.Empty), "OtbBudgetId");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetPlanById_Valid_And_Invalid()
    {
        var validator = new GetPlanByIdQueryValidator();
        Valid(validator, new GetPlanByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetPlanByIdQuery(Guid.Empty), "PlanId");
    }

    [Fact]
    public void ListPlans_Valid_And_Invalid()
    {
        var validator = new ListPlansQueryValidator();
        Valid(validator, new ListPlansQuery(new PaginationParams(1, 20), null, null, null, null));
        Valid(validator, new ListPlansQuery(new PaginationParams(1, 20), "SALES", "2026-12", "APPROVED", Guid.NewGuid()));

        Invalid(validator, new ListPlansQuery(new PaginationParams(0, 20), null, null, null, null), "Paging.Page");
        Invalid(validator, new ListPlansQuery(new PaginationParams(1, 0), null, null, null, null), "Paging.PageSize");
        Invalid(validator, new ListPlansQuery(new PaginationParams(1, 101), null, null, null, null), "Paging.PageSize");
        Invalid(validator, new ListPlansQuery(new PaginationParams(1, 20), "WEEKLY", null, null, null), "PlanType");
        Invalid(validator, new ListPlansQuery(new PaginationParams(1, 20), null, null, "FILED", null), "Status");
    }

    [Fact]
    public void GetForecastById_Valid_And_Invalid()
    {
        var validator = new GetForecastByIdQueryValidator();
        Valid(validator, new GetForecastByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetForecastByIdQuery(Guid.Empty), "ForecastId");
    }

    [Fact]
    public void ListForecasts_Valid_And_Invalid()
    {
        var validator = new ListForecastsQueryValidator();
        Valid(validator, new ListForecastsQuery(new PaginationParams(1, 20), null, null, null));

        Invalid(validator, new ListForecastsQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListForecastsQuery(new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
    }

    [Fact]
    public void GetForecastEvaluationById_Valid_And_Invalid()
    {
        var validator = new GetForecastEvaluationByIdQueryValidator();
        Valid(validator, new GetForecastEvaluationByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetForecastEvaluationByIdQuery(Guid.Empty), "ForecastEvaluationId");
    }

    [Fact]
    public void ListForecastEvaluations_Valid_And_Invalid()
    {
        var validator = new ListForecastEvaluationsQueryValidator();
        Valid(validator, new ListForecastEvaluationsQuery(new PaginationParams(1, 20), null));

        Invalid(validator, new ListForecastEvaluationsQuery(new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListForecastEvaluationsQuery(new PaginationParams(1, 0), null), "Paging.PageSize");
    }

    [Fact]
    public void GetReplenishmentSuggestionById_Valid_And_Invalid()
    {
        var validator = new GetReplenishmentSuggestionByIdQueryValidator();
        Valid(validator, new GetReplenishmentSuggestionByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReplenishmentSuggestionByIdQuery(Guid.Empty), "ReplenishmentSuggestionId");
    }

    [Fact]
    public void ListReplenishmentSuggestions_Valid_And_Invalid()
    {
        var validator = new ListReplenishmentSuggestionsQueryValidator();
        Valid(validator, new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), null, null, "ORDERED"));

        Invalid(validator, new ListReplenishmentSuggestionsQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListReplenishmentSuggestionsQuery(new PaginationParams(1, 20), null, null, "SHIPPED"), "Status");
    }

    [Fact]
    public void GetAssortmentById_Valid_And_Invalid()
    {
        var validator = new GetAssortmentByIdQueryValidator();
        Valid(validator, new GetAssortmentByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetAssortmentByIdQuery(Guid.Empty), "AssortmentId");
    }

    [Fact]
    public void ListAssortments_Valid_And_Invalid()
    {
        var validator = new ListAssortmentsQueryValidator();
        Valid(validator, new ListAssortmentsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListAssortmentsQuery(new PaginationParams(1, 20), null, null, "DELISTED"));

        Invalid(validator, new ListAssortmentsQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListAssortmentsQuery(new PaginationParams(1, 20), null, null, "HIDDEN"), "Status");
    }

    [Fact]
    public void GetOtbBudgetById_Valid_And_Invalid()
    {
        var validator = new GetOtbBudgetByIdQueryValidator();
        Valid(validator, new GetOtbBudgetByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetOtbBudgetByIdQuery(Guid.Empty), "OtbBudgetId");
    }

    [Fact]
    public void ListOtbBudgets_Valid_And_Invalid()
    {
        var validator = new ListOtbBudgetsQueryValidator();
        Valid(validator, new ListOtbBudgetsQuery(new PaginationParams(1, 20), null, null));

        Invalid(validator, new ListOtbBudgetsQuery(new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListOtbBudgetsQuery(new PaginationParams(1, 101), null, null), "Paging.PageSize");
    }
}

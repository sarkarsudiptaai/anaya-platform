using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Assortments;
using Anaya.Planning.Application.Commands.ForecastEvaluations;
using Anaya.Planning.Application.Commands.Forecasts;
using Anaya.Planning.Application.Commands.OtbBudgets;
using Anaya.Planning.Application.Commands.Plans;
using Anaya.Planning.Application.Commands.ReplenishmentSuggestions;
using Anaya.Planning.Domain;
using Anaya.Planning.Infrastructure;
using Anaya.Planning.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>
/// Database-gated tests (skipped unless PLANNING_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (forecast per SKU + store + period per tenant, assortment per store +
/// SKU per tenant) are enforced by the database, the tenant query filter
/// hides other tenants' rows, the one in-service FK
/// (forecast_evaluations.forecast_id → forecasts.id, Restrict) is
/// enforced by the database, and the real <c>EfInboxStore</c> records an
/// event id exactly once — the second recording returns false.
///
/// The schema is sql/14_planning.sql (8 tables, schema "planning"), run by
/// Babi — never by EF migrations. These tests assume it is already applied
/// to the database PLANNING_TEST_CONNECTION points at.
/// </summary>
public sealed class PlanningDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public PlanningDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task Plan_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        Guid planId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreatePlanCommandHandler(
                new PlanRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreatePlanCommand(new CreatePlanRequest("SALES", "2026-12", null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            planId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == planId);
            plan.Should().NotBeNull();
            plan!.TenantId.Should().Be(_fixture.TenantId);
            plan.PlanType.Should().Be("SALES");
            plan.Period.Should().Be("2026-12");
            plan.Status.Should().Be(Plan.Draft);
            plan.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == planId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.PlanCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_RoundTrips_Plan_Forecast_Actual_Evaluate_Suggestion_Approve()
    {
        Guid planId;
        Guid forecastId;
        Guid evaluationId;
        Guid suggestionId;
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var plans = new PlanRepository(db);
            var forecasts = new ForecastRepository(db);
            var evaluations = new ForecastEvaluationRepository(db);
            var suggestions = new ReplenishmentSuggestionRepository(db);

            var plan = await new CreatePlanCommandHandler(plans, db, outbox, tenant)
                .Handle(new CreatePlanCommand(
                    new CreatePlanRequest("SALES", "2026-12", storeId)),
                    CancellationToken.None);
            plan.IsSuccess.Should().BeTrue();
            planId = plan.Value!.Id;

            var approved = await new ApprovePlanCommandHandler(plans, db, outbox, tenant)
                .Handle(new ApprovePlanCommand(planId), CancellationToken.None);
            approved.IsSuccess.Should().BeTrue();
            approved.Value!.Status.Should().Be(Plan.Approved);

            var forecast = await new CreateForecastCommandHandler(forecasts, db, outbox, tenant)
                .Handle(new CreateForecastCommand(
                    new CreateForecastRequest(skuId, storeId, "2026-12", 120m)),
                    CancellationToken.None);
            forecast.IsSuccess.Should().BeTrue();
            forecastId = forecast.Value!.Id;

            var actual = await new RecordActualQtyCommandHandler(forecasts, evaluations, db)
                .Handle(new RecordActualQtyCommand(forecastId,
                    new RecordActualQtyRequest(96m)), CancellationToken.None);
            actual.IsSuccess.Should().BeTrue();
            actual.Value!.ActualQty.Should().Be(96m);

            // K47 on this one row: WAPE = |96 − 120| / 96 × 100 = 25;
            // Bias = (120 − 96) / 96 × 100 = 25.
            var evaluation = await new CreateForecastEvaluationCommandHandler(
                    forecasts, evaluations, db, outbox, tenant)
                .Handle(new CreateForecastEvaluationCommand(
                    new CreateForecastEvaluationRequest(forecastId, 25m, 25m)),
                    CancellationToken.None);
            evaluation.IsSuccess.Should().BeTrue();
            evaluationId = evaluation.Value!.Id;

            var suggestion = await new CreateReplenishmentSuggestionCommandHandler(
                    suggestions, db, outbox, tenant)
                .Handle(new CreateReplenishmentSuggestionCommand(
                    new CreateReplenishmentSuggestionRequest(skuId, storeId, 50m, "Low stock")),
                    CancellationToken.None);
            suggestion.IsSuccess.Should().BeTrue();
            suggestionId = suggestion.Value!.Id;

            var approver = Guid.NewGuid();
            var approvedSuggestion = await new ApproveReplenishmentSuggestionCommandHandler(
                    suggestions, db, outbox, tenant)
                .Handle(new ApproveReplenishmentSuggestionCommand(suggestionId, approver),
                    CancellationToken.None);
            approvedSuggestion.IsSuccess.Should().BeTrue();
            approvedSuggestion.Value!.Status.Should().Be(ReplenishmentSuggestion.Approved);
            approvedSuggestion.Value.ApprovedBy.Should().Be(approver);

            var ordered = await new MarkOrderedReplenishmentSuggestionCommandHandler(
                    suggestions, db, outbox, tenant)
                .Handle(new MarkOrderedReplenishmentSuggestionCommand(suggestionId),
                    CancellationToken.None);
            ordered.IsSuccess.Should().BeTrue();
            ordered.Value!.Status.Should().Be(ReplenishmentSuggestion.Ordered);
        }

        // A fresh context re-reads the whole flow from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == planId);
            plan!.Status.Should().Be(Plan.Approved);

            var forecast = await db.Forecasts.FirstOrDefaultAsync(f => f.Id == forecastId);
            forecast!.ForecastQty.Should().Be(120m);
            forecast.ActualQty.Should().Be(96m);

            var evaluation = await db.ForecastEvaluations
                .FirstOrDefaultAsync(e => e.Id == evaluationId);
            evaluation!.Wape.Should().Be(25m);
            evaluation.Bias.Should().Be(25m);

            var suggestion = await db.ReplenishmentSuggestions
                .FirstOrDefaultAsync(s => s.Id == suggestionId);
            suggestion!.Status.Should().Be(ReplenishmentSuggestion.Ordered);

            var outbox = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .Select(e => e.EventType)
                .ToListAsync();
            outbox.Should().Contain("PlanCreated");
            outbox.Should().Contain("PlanApproved");
            outbox.Should().Contain("ForecastRecorded");
            outbox.Should().Contain("ForecastEvaluated");
            outbox.Should().Contain("ReplenishmentSuggested");
            outbox.Should().Contain("ReplenishmentApproved");
            outbox.Should().Contain("ReplenishmentOrdered");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_EnforcedByDatabase_ForecastAndAssortment()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var forecast = Forecast.Create(skuId, storeId, "2026-12", 120m).Value!;
            db.Forecasts.Add(forecast);
            await db.SaveChangesAsync();

            var duplicate = Forecast.Create(skuId, storeId, "2026-12", 200m).Value!;
            db.Forecasts.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
            db.Entry(duplicate).State = EntityState.Detached;

            var assortment = Assortment.Create(storeId, skuId, new DateOnly(2026, 12, 1)).Value!;
            db.Assortments.Add(assortment);
            await db.SaveChangesAsync();

            var duplicateAssortment = Assortment.Create(storeId, skuId, new DateOnly(2027, 1, 1)).Value!;
            db.Assortments.Add(duplicateAssortment);
            var act2 = async () => await db.SaveChangesAsync();
            await act2.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var otherTenantId = Guid.NewGuid();
        Guid otherPlanId;

        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var tenant = new FixedTenantProvider(otherTenantId);
            var handler = new CreatePlanCommandHandler(
                new PlanRepository(otherDb), otherDb,
                new OutboxWriter(otherDb, tenant), tenant);

            var result = await handler.Handle(
                new CreatePlanCommand(new CreatePlanRequest("SALES", "2026-12", null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            otherPlanId = result.Value!.Id;
        }

        try
        {
            using (var db = _fixture.CreateDbContext())
            {
                var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == otherPlanId);
                plan.Should().BeNull();

                var list = await db.Plans.ToListAsync();
                list.Should().NotContain(p => p.Id == otherPlanId);
            }
        }
        finally
        {
            // The fixture only cleans the fixture tenant — remove the
            // other tenant's row directly.
            using (var otherDb = _fixture.CreateDbContext(otherTenantId))
            {
                var plan = await otherDb.Plans.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(p => p.Id == otherPlanId);
                if (plan is not null)
                {
                    otherDb.Plans.Remove(plan);
                    await otherDb.SaveChangesAsync();
                }
            }
        }
    }

    [RequiresPostgres]
    public async Task ForecastEvaluation_ForeignKey_Enforced_Restrict()
    {
        Guid forecastId;

        using (var db = _fixture.CreateDbContext())
        {
            var forecast = Forecast.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12", 120m).Value!;
            db.Forecasts.Add(forecast);
            await db.SaveChangesAsync();
            forecastId = forecast.Id;

            var evaluation = ForecastEvaluation.Create(forecastId, 25m, 25m).Value!;
            db.ForecastEvaluations.Add(evaluation);
            await db.SaveChangesAsync();

            db.Forecasts.Remove(forecast);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // The evaluation still exists — the forecast was not deleted.
        using (var db = _fixture.CreateDbContext())
        {
            var forecast = await db.Forecasts.FirstOrDefaultAsync(f => f.Id == forecastId);
            forecast.Should().NotBeNull();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        var eventId = "PlanningTest:" + Guid.NewGuid().ToString("N");

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();
            await db.SaveChangesAsync();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();
            await db.SaveChangesAsync();
        }
    }
}

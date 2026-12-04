using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.Dashboards;
using Anaya.Reporting.Application.Commands.Dashlets;
using Anaya.Reporting.Application.Commands.ReportSnapshots;
using Anaya.Reporting.Application.Queries.Dashboards;
using Anaya.Reporting.Application.Queries.Definitions;
using Anaya.Reporting.Application.Queries.KpiValues;
using Anaya.Reporting.Application.Queries.ReportSnapshots;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using FluentValidation.TestHelper;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// One fact per validator — 19 in total: 8 commands + 11 queries.
/// The validators assert against <c>Request.*</c> properties, and the
/// paging rules report <c>Paging.Page</c> / <c>Paging.PageSize</c>
/// (SERVICE_BLUEPRINT.md §5 "uniqueness in handlers, never validators").
/// Note these validators are exercised for real by the handlers' own
/// pipeline on Babi's machine; here we test the rule set directly.
/// </summary>
public sealed class ValidatorTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Me = Guid.NewGuid();

    private static DashletPosition Pos(int x, int y) => new(x, y, 1, 1);

    // -- command validators ------------------------------------------------

    [Fact]
    public void CreateDashboardValidator_EmptyName_Fails()
    {
        var validator = new CreateDashboardCommandValidator();
        var result = validator.TestValidate(new CreateDashboardCommand(
            new CreateDashboardRequest("", "ROLE", "OWNER", false), Me));
        result.ShouldHaveValidationErrorFor(c => c.Request.Name);
    }

    [Fact]
    public void CreateDashboardValidator_BadOwnerType_Fails()
    {
        var validator = new CreateDashboardCommandValidator();
        var result = validator.TestValidate(new CreateDashboardCommand(
            new CreateDashboardRequest("My dashboard", "TEAM", "OWNER", false), Me));
        result.ShouldHaveValidationErrorFor(c => c.Request.OwnerType);
    }

    [Fact]
    public void UpdateDashboardValidator_EmptyName_Fails()
    {
        var validator = new UpdateDashboardCommandValidator();
        var result = validator.TestValidate(new UpdateDashboardCommand(Guid.NewGuid(),
            new UpdateDashboardRequest("", false), Me));
        result.ShouldHaveValidationErrorFor(c => c.Request.Name);
    }

    [Fact]
    public void DeleteDashboardValidator_EmptyDashboardId_Fails()
    {
        var validator = new DeleteDashboardCommandValidator();
        var result = validator.TestValidate(new DeleteDashboardCommand(Guid.Empty, Me));
        result.ShouldHaveValidationErrorFor(c => c.DashboardId);
    }

    [Fact]
    public void AddDashletValidator_EmptyTitle_Fails()
    {
        var validator = new AddDashletCommandValidator();
        var result = validator.TestValidate(new AddDashletCommand(Guid.NewGuid(),
            new AddDashletRequest("", Dashlet.KpiCard, new[] { "K01" }, null,
                KpiDimensions.Empty, null, Pos(0, 0)), Me));
        result.ShouldHaveValidationErrorFor(c => c.Request.Title);
    }

    [Fact]
    public void UpdateDashletValidator_EmptyTitle_Fails()
    {
        var validator = new UpdateDashletCommandValidator();
        var result = validator.TestValidate(new UpdateDashletCommand(Guid.NewGuid(),
            new UpdateDashletRequest("", Dashlet.KpiCard, new[] { "K01" }, null,
                KpiDimensions.Empty, null, Pos(0, 0)), Me));
        result.ShouldHaveValidationErrorFor(c => c.Request.Title);
    }

    [Fact]
    public void RemoveDashletValidator_EmptyDashletId_Fails()
    {
        var validator = new RemoveDashletCommandValidator();
        var result = validator.TestValidate(new RemoveDashletCommand(Guid.Empty, Me));
        result.ShouldHaveValidationErrorFor(c => c.DashletId);
    }

    [Fact]
    public void ReorderDashletsValidator_EmptyList_Fails()
    {
        var validator = new ReorderDashletsCommandValidator();
        var result = validator.TestValidate(new ReorderDashletsCommand(Guid.NewGuid(),
            Array.Empty<Guid>(), Me));
        result.ShouldHaveValidationErrorFor(c => c.OrderedDashletIds);
    }

    // -- query validators ---------------------------------------------------

    [Fact]
    public void GetDashboardByIdValidator_EmptyId_Fails()
    {
        var validator = new GetDashboardByIdQueryValidator();
        var result = validator.TestValidate(new GetDashboardByIdQuery(Guid.Empty));
        result.ShouldHaveValidationErrorFor(q => q.DashboardId);
    }

    [Fact]
    public void GetDashboardWithDashletsValidator_EmptyId_Fails()
    {
        var validator = new GetDashboardWithDashletsQueryValidator();
        var result = validator.TestValidate(new GetDashboardWithDashletsQuery(Guid.Empty));
        result.ShouldHaveValidationErrorFor(q => q.DashboardId);
    }

    [Fact]
    public void ListDashboardsValidator_BadPage_Fails()
    {
        var validator = new ListDashboardsQueryValidator();
        var result = validator.TestValidate(new ListDashboardsQuery(new PaginationParams(0, 20), null, null));
        result.ShouldHaveValidationErrorFor(q => q.Paging.Page);
    }

    [Fact]
    public void GetKpiDefinitionValidator_EmptyKpiId_Fails()
    {
        var validator = new GetKpiDefinitionQueryValidator();
        var result = validator.TestValidate(new GetKpiDefinitionQuery(""));
        result.ShouldHaveValidationErrorFor(q => q.KpiId);
    }

    [Fact]
    public void ListKpiDefinitionsValidator_BadPageSize_Fails()
    {
        var validator = new ListKpiDefinitionsQueryValidator();
        var result = validator.TestValidate(new ListKpiDefinitionsQuery(new PaginationParams(1, 0), null));
        result.ShouldHaveValidationErrorFor(q => q.Paging.PageSize);
    }

    [Fact]
    public void GetReportDefinitionValidator_EmptyReportId_Fails()
    {
        var validator = new GetReportDefinitionQueryValidator();
        var result = validator.TestValidate(new GetReportDefinitionQuery(""));
        result.ShouldHaveValidationErrorFor(q => q.ReportId);
    }

    [Fact]
    public void ListReportDefinitionsValidator_BadPage_Fails()
    {
        var validator = new ListReportDefinitionsQueryValidator();
        var result = validator.TestValidate(new ListReportDefinitionsQuery(new PaginationParams(0, 20), null));
        result.ShouldHaveValidationErrorFor(q => q.Paging.Page);
    }

    [Fact]
    public void GetKpiValueValidator_EmptyKpiId_Fails()
    {
        var validator = new GetKpiValueQueryValidator();
        var result = validator.TestValidate(new GetKpiValueQuery("", "2026-12-04",
            KpiDimensions.Empty));
        result.ShouldHaveValidationErrorFor(q => q.KpiId);
    }

    [Fact]
    public void GetReportSnapshotValidator_EmptyId_Fails()
    {
        var validator = new GetReportSnapshotQueryValidator();
        var result = validator.TestValidate(new GetReportSnapshotQuery(Guid.Empty));
        result.ShouldHaveValidationErrorFor(q => q.SnapshotId);
    }

    [Fact]
    public void ListReportSnapshotsValidator_BadPage_Fails()
    {
        var validator = new ListReportSnapshotsQueryValidator();
        var result = validator.TestValidate(new ListReportSnapshotsQuery(new PaginationParams(0, 20), null, null, null));
        result.ShouldHaveValidationErrorFor(q => q.Paging.Page);
    }

    [Fact]
    public void ListKpiValuesValidator_BadPage_Fails()
    {
        var validator = new ListKpiValuesQueryValidator();
        var result = validator.TestValidate(new ListKpiValuesQuery(new PaginationParams(0, 20), null, null));
        result.ShouldHaveValidationErrorFor(q => q.Paging.Page);
    }

    // -- positive controls (the validators are the same shape as Planning's:
    // a well-formed command/query must pass) ------------------------------

    [Fact]
    public void CreateDashboardValidator_WellFormedCommand_Passes()
    {
        var validator = new CreateDashboardCommandValidator();
        var result = validator.TestValidate(new CreateDashboardCommand(
            new CreateDashboardRequest("Daily sales", "ROLE", "CASHIER", true), Me));
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void RecomputeReportValidator_WellFormedCommand_Passes()
    {
        var validator = new RecomputeReportCommandValidator();
        var result = validator.TestValidate(new RecomputeReportCommand(
            new RecomputeReportRequest("R01", "2026-12-04", KpiDimensions.Empty)));
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void ListKpiDefinitionsValidator_WellFormedQuery_Passes()
    {
        var validator = new ListKpiDefinitionsQueryValidator();
        var result = validator.TestValidate(new ListKpiDefinitionsQuery(new PaginationParams(1, 20), null));
        result.ShouldNotHaveAnyValidationErrors();
    }
}

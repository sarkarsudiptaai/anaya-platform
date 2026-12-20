using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>Slice 11 platform domain facts (E9). Pure, no database.</summary>
public sealed class Slice11PlatformTests
{
    [Fact]
    public void Setting_TypedValueValidated()
    {
        TenantSetting.Create("features.pos", null, "BOOL", "yes", null, true, null).IsFailure.Should().BeTrue();
        TenantSetting.Create("features.pos", null, "BOOL", "true", null, true, null).IsSuccess.Should().BeTrue();
        TenantSetting.Create("x", null, "INT", "1.5", null, false, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EffectiveSetting_StoreOverrideWins()
    {
        var store = Guid.NewGuid();
        var tenant = TenantSetting.Create("k", null, "STRING", "tenant", null, false, null).Value!;
        var storeRow = TenantSetting.Create("k", null, "STRING", "store", store, false, null).Value!;
        PlatformEngines.EffectiveSetting(new[] { tenant, storeRow }, "k", store)!.Value.Should().Be("store");
        PlatformEngines.EffectiveSetting(new[] { tenant, storeRow }, "k", null)!.Value.Should().Be("tenant");
        PlatformEngines.EffectiveSetting(new[] { tenant }, "missing", null).Should().BeNull();
    }

    [Fact]
    public void Numbering_AllocatesFormatsAndResetsPerFiscalYear()
    {
        var series = NumberingSeries.Create("POS_INVOICE", null, "INV/{FY}/", "", 6, "FISCAL_YEAR", 50).Value!;
        var first = series.Allocate(1, "2026-27").Value;
        first.Should().Be((1L, 1L));
        series.Format(1, "2026-27", new DateOnly(2026, 12, 20)).Should().Be("INV/2026-27/000001");
        series.Allocate(50, "2026-27").Value.Should().Be((2L, 51L));
        series.Allocate(1, "2027-28").Value.Should().Be((1L, 1L)); // reset, never reissue old period
    }

    [Fact]
    public void NumberingAllocation_GapIsUnreportedTail()
    {
        var alloc = NumberingAllocation.Create(Guid.NewGuid(), "POS_INVOICE", null, "2026-27", 1, 50, "OFFLINE_BLOCK", "till-1");
        alloc.Gap.Should().Be((1L, 50L));
        alloc.ReportUsed(37).IsSuccess.Should().BeTrue();
        alloc.Gap.Should().Be((38L, 50L));
        alloc.ReportUsed(51).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Approval_MakerCheckerAndOrderedSteps()
    {
        var maker = Guid.NewGuid(); var approver = Guid.NewGuid(); var second = Guid.NewGuid();
        var req = ApprovalRequest.Create(Guid.NewGuid(), "PURCHASE_ORDER", "PO-1", 100000, maker,
            "ORDERED", 2, DateTimeOffset.UtcNow, 48, null).Value!;
        req.Decide(maker, "APPROVE", 0).IsFailure.Should().BeTrue(); // self-approve blocked
        req.Decide(approver, "APPROVE", 0).Value.Should().Be("PENDING");
        req.CurrentStep.Should().Be(2);
        req.Decide(second, "APPROVE", 1).Value.Should().Be("APPROVED");
        req.Decide(second, "APPROVE", 2).IsFailure.Should().BeTrue(); // terminal
    }

    [Fact]
    public void Approval_ParallelNeedsDistinctApprovers_AndRejectTerminates()
    {
        var maker = Guid.NewGuid();
        var req = ApprovalRequest.Create(null, "REFUND", "R-1", 500, maker, "PARALLEL", 2,
            DateTimeOffset.UtcNow, 48, null).Value!;
        req.Decide(Guid.NewGuid(), "APPROVE", 0).Value.Should().Be("PENDING");
        req.Decide(Guid.NewGuid(), "REJECT", 1).Value.Should().Be("REJECTED");
    }

    [Fact]
    public void ApprovalChain_NarrowestBandWins()
    {
        var wide = ApprovalChain.Create("PO", 0, null, "ORDERED", 48).Value!;
        var narrow = ApprovalChain.Create("PO", 50000, 200000, "ORDERED", 24).Value!;
        PlatformEngines.SelectChain(new[] { wide, narrow }, "PO", 100000).Should().Be(narrow);
        PlatformEngines.SelectChain(new[] { wide, narrow }, "PO", 1000).Should().Be(wide);
        PlatformEngines.SelectChain(new[] { narrow }, "PO", 1000).Should().BeNull();
    }

    [Fact]
    public void Workflow_ValidationAndRequiredFields()
    {
        var json = """{"states":["DRAFT","APPROVED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"APPROVED","requiredFields":["approverId"]}]}""";
        PlatformEngines.ValidateWorkflow(json).IsSuccess.Should().BeTrue();
        PlatformEngines.ValidateWorkflow("""{"states":["A"],"initial":"B"}""").IsFailure.Should().BeTrue();
        PlatformEngines.CanTransition(json, "DRAFT", "APPROVED", new[] { "approverId" }).IsSuccess.Should().BeTrue();
        PlatformEngines.CanTransition(json, "DRAFT", "APPROVED", Array.Empty<string>()).IsFailure.Should().BeTrue();
        PlatformEngines.CanTransition(json, "APPROVED", "DRAFT", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Calendar_FiscalYearPeriodsAndPostingLock()
    {
        PlatformEngines.FiscalYearLabel(new DateOnly(2026, 12, 20), 4).Should().Be("2026-27");
        PlatformEngines.FiscalYearLabel(new DateOnly(2027, 2, 1), 4).Should().Be("2026-27");
        var periods = PlatformEngines.FiscalPeriods(2026, 4);
        periods.Should().HaveCount(12);
        periods[0].Should().Be(("2026-04", new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30)));
        var closed = FiscalPeriod.Create("2026-04", new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30)).Value!;
        closed.SetStatus("CLOSED");
        PlatformEngines.PostingAllowed(new DateOnly(2026, 4, 15), null, new[] { closed }).IsFailure.Should().BeTrue();
        PlatformEngines.PostingAllowed(new DateOnly(2026, 5, 1), new DateOnly(2026, 4, 30), Array.Empty<FiscalPeriod>()).IsSuccess.Should().BeTrue();
        closed.SetStatus("LOCKED"); closed.SetStatus("OPEN").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Templates_RetailDefaultAndDataOnlyPacks()
    {
        IndustryTemplates.All.Select(t => t.Code).Should().Contain(new[]
            { "RETAIL", "GROCERY", "APPAREL", "PHARMA", "MANUFACTURING", "DISTRIBUTION" });
        var retail = IndustryTemplates.Find("retail")!;
        retail.Settings.Should().Contain(s => s.Key == "features.pos" && s.Value == "true");
        retail.Workflows.Should().ContainKey("PURCHASE_ORDER");
        IndustryTemplates.Find("nope").Should().BeNull();
    }

    [Fact]
    public void ReferenceCode_SystemCannotDeactivate_AndScopeFailsClosed()
    {
        var system = ReferenceCode.Create("RETURN_REASON", "DAMAGED", "Damaged", 0, true).Value!;
        system.Deactivate().IsFailure.Should().BeTrue();
        var store = Guid.NewGuid();
        PlatformEngines.ScopeAllows(Array.Empty<UserDataScope>(), "STORE", store, false).Should().BeFalse();
        PlatformEngines.ScopeAllows(Array.Empty<UserDataScope>(), "STORE", store, true).Should().BeTrue();
    }

    [Fact]
    public void TaxEngine_InclusiveSplitAndFailClosed()
    {
        var intra = TaxEngine.Compute(new TaxInput(1180m, 18m)).Value!;
        intra.TaxableValue.Should().Be(1000m);
        intra.TaxAmount.Should().Be(180m);
        intra.CgstAmount.Should().Be(90m);
        intra.SgstAmount.Should().Be(90m);
        var inter = TaxEngine.Compute(new TaxInput(1180m, 18m, InterState: true)).Value!;
        inter.IgstAmount.Should().Be(180m);
        TaxEngine.Compute(new TaxInput(100m, null)).IsFailure.Should().BeTrue(); // never silent 0%
        var exclusive = TaxEngine.Compute(new TaxInput(1000m, 18m, TaxInclusive: false)).Value!;
        exclusive.Total.Should().Be(1180m);
        var composition = TaxEngine.Compute(new TaxInput(1000m, 18m, Scheme: "COMPOSITION")).Value!;
        composition.TaxAmount.Should().Be(0m);
        var reverse = TaxEngine.Compute(new TaxInput(1000m, 18m, TaxInclusive: false, ReverseCharge: true)).Value!;
        reverse.Total.Should().Be(1000m);
        reverse.TaxAmount.Should().Be(180m);
    }
}

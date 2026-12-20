using Anaya.Exceptions.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>Slice 13 deterministic detection + human gate (S-E14.5–S-E14.8).
/// No model: rules with thresholds; execution only after maker-checker
/// approval; rollback carries the before-image.</summary>
public sealed class Slice13Tests
{
    private static DetectionRule Rule(decimal threshold = 100) =>
        DetectionRule.Create("CASH-VAR", DetectionRule.CashVariance, threshold,
            AnomalyEvent.Medium, 24, null).Value!;

    [Fact]
    public void Detection_AboveThresholdHits_SeverityEscalatesByDoubling()
    {
        var entity = Guid.NewGuid();
        var hits = DetectionEngine.Evaluate(new[] { Rule() },
            new[]
            {
                new DetectionObservation(DetectionRule.CashVariance, "Store", entity, 50, "ok"),
                new DetectionObservation(DetectionRule.CashVariance, "Store", entity, 450, "bad"),
            }, new DateOnly(2026, 12, 20));
        hits.Should().HaveCount(1);
        hits[0].Severity.Should().Be(AnomalyEvent.Critical); // MEDIUM + 2 doublings
    }

    [Fact]
    public void Detection_CorrelationKey_StablePerRuleEntityDay()
    {
        var entity = Guid.NewGuid();
        var obs = new[] { new DetectionObservation(DetectionRule.CashVariance, "Store", entity, 200, "x") };
        var a = DetectionEngine.Evaluate(new[] { Rule() }, obs, new DateOnly(2026, 12, 20));
        var b = DetectionEngine.Evaluate(new[] { Rule() }, obs, new DateOnly(2026, 12, 20));
        a[0].CorrelationKey.Should().Be(b[0].CorrelationKey);
    }

    [Fact]
    public void Execution_UnapprovedNeverExecutes_MakerChecker_Rollback()
    {
        var proposer = Guid.NewGuid(); var approver = Guid.NewGuid();
        var e = RecommendationExecution.Propose(null, AiRecommendation.Price,
            Guid.NewGuid(), RecommendationSource.DeterministicRule,
            "{\"price\":100}", "{\"price\":90}", "markdown", proposer).Value!;
        e.Execute().IsFailure.Should().BeTrue();          // human gate
        e.Approve(proposer).IsFailure.Should().BeTrue();  // maker-checker
        e.Approve(approver).IsSuccess.Should().BeTrue();
        e.Execute().IsSuccess.Should().BeTrue();
        e.Rollback().IsSuccess.Should().BeTrue();
        e.Status.Should().Be(RecommendationExecution.RolledBack);
    }

    [Fact]
    public void Sla_EscalationAndAutoClosePolicy()
    {
        var opened = new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
        var due = CaseSlaEngine.DueAt(opened, 24);
        CaseSlaEngine.EscalationLevel(ExceptionCase.Open, opened, due,
            opened.AddHours(30)).Should().Be(1);
        CaseSlaEngine.EscalationLevel(ExceptionCase.Resolved, opened, due,
            opened.AddDays(9)).Should().Be(0);
        CaseSlaEngine.ShouldAutoClose(ExceptionCase.Resolved, opened,
            opened.AddDays(8), 7).Should().BeTrue();
        CaseSlaEngine.ShouldAutoClose(ExceptionCase.Open, opened,
            opened.AddDays(30), 7).Should().BeFalse();
    }

    [Fact]
    public void AuditChain_TamperBreaksVerification()
    {
        var tenant = Guid.NewGuid(); var actor = Guid.NewGuid(); var entity = Guid.NewGuid();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var e1 = AuditChainEntry.Append(1, AuditChainEngine.Genesis, tenant, actor,
            "PRICE_CHANGED", "Sku", entity, "{\"p\":1}", "{\"p\":2}", "Pricing", t);
        var e2 = AuditChainEntry.Append(2, e1.Hash, tenant, actor,
            "STOCK_ADJUSTED", "Sku", entity, null, "{\"q\":5}", "Inventory", t.AddMinutes(1));
        AuditChainEngine.ChainRow Row(AuditChainEntry e, string? after = null) => new(
            e.PrevHash, e.Hash, e.TenantId, e.ActorId, e.Action, e.EntityType, e.EntityId,
            e.BeforeJson, after ?? e.AfterJson, e.OccurredAt);
        AuditChainEngine.Verify(new[] { Row(e1), Row(e2) }).Should().Be(-1);
        AuditChainEngine.Verify(new[] { Row(e1, "{\"p\":999}"), Row(e2) }).Should().Be(0);
    }
}

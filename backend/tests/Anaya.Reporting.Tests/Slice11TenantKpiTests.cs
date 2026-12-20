using Anaya.Reporting.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>Slice 11 tenant KPI formula facts (S-E9.15).</summary>
public sealed class Slice11TenantKpiTests
{
    [Fact]
    public void Formula_EvaluatesComponentsWithPrecedence()
    {
        var values = new Dictionary<string, decimal>
        {
            ["K08.netSales"] = 100000m, ["K08.billCount"] = 250m, ["returns"] = 5000m,
        };
        KpiFormulaEngine.Evaluate("K08.netSales / K08.billCount", values).Value.Should().Be(400m);
        KpiFormulaEngine.Evaluate("(K08.netSales - returns) / K08.billCount", values).Value.Should().Be(380m);
        KpiFormulaEngine.Identifiers("K08.netSales / K08.billCount")
            .Should().Equal("K08.netSales", "K08.billCount");
    }

    [Fact]
    public void Formula_FailsClosedOnMissingComponentAndDivZero()
    {
        KpiFormulaEngine.Evaluate("missing / 2", new Dictionary<string, decimal>())
            .IsFailure.Should().BeTrue();
        KpiFormulaEngine.Evaluate("10 / (2 - 2)", new Dictionary<string, decimal>())
            .IsFailure.Should().BeTrue();
        KpiFormulaEngine.Validate("10 +").IsFailure.Should().BeTrue();
        KpiFormulaEngine.Validate("evil(); drop").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void TenantKpi_CreateValidatesFormula()
    {
        TenantKpiDefinition.Create("MY_KPI", "Mine", "a / b", new[] { "store", "attr:fabric" }, "INR", "0 6 * * *")
            .IsSuccess.Should().BeTrue();
        TenantKpiDefinition.Create("MY_KPI", "Mine", "a /", null, null, null).IsFailure.Should().BeTrue();
    }
}

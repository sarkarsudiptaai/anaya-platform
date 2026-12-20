using Anaya.Inventory.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>Slice 11 stock policy facts (S-E9.11).</summary>
public sealed class Slice11StockPolicyTests
{
    private static PickPolicyEngine.BatchCandidate Batch(string code, DateOnly? expiry,
        DateOnly? mfg, decimal qty = 10, string status = "ACTIVE") =>
        new(Guid.NewGuid(), code, expiry, mfg, qty, status);

    [Fact]
    public void PickOrder_FefoFifoLifo_ExpiredAndRecalledNeverPicked()
    {
        var today = new DateOnly(2026, 12, 20);
        var batches = new[]
        {
            Batch("B-LATE", new DateOnly(2027, 6, 1), new DateOnly(2026, 1, 1)),
            Batch("B-EARLY", new DateOnly(2027, 1, 1), new DateOnly(2026, 6, 1)),
            Batch("B-EXPIRED", new DateOnly(2026, 1, 1), new DateOnly(2025, 1, 1)),
            Batch("B-RECALLED", new DateOnly(2027, 1, 1), new DateOnly(2026, 1, 1), status: "RECALLED"),
        };
        PickPolicyEngine.Order(batches, "FEFO", today).Select(b => b.BatchCode)
            .Should().Equal("B-EARLY", "B-LATE");
        PickPolicyEngine.Order(batches, "FIFO", today).Select(b => b.BatchCode)
            .Should().Equal("B-LATE", "B-EARLY");
        PickPolicyEngine.Order(batches, "LIFO", today).Select(b => b.BatchCode)
            .Should().Equal("B-EARLY", "B-LATE");
    }

    [Fact]
    public void Policy_SerialAndExpirySaleGate()
    {
        var policy = SkuStockPolicy.Create(Guid.NewGuid(), true, true, "FEFO", 30, true, true).Value!;
        policy.ValidateSale(null, new DateOnly(2027, 1, 1), true, new DateOnly(2026, 12, 20))
            .IsFailure.Should().BeTrue(); // serial required
        policy.ValidateSale("SN-1", new DateOnly(2026, 1, 1), true, new DateOnly(2026, 12, 20))
            .IsFailure.Should().BeTrue(); // expired blocked
        policy.ValidateSale("SN-1", new DateOnly(2027, 1, 1), true, new DateOnly(2026, 12, 20))
            .IsSuccess.Should().BeTrue();
        SkuStockPolicy.Create(null, false, true, "FEFO", 30, true, true).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void NearExpiry_WithinAlertWindow()
    {
        var today = new DateOnly(2026, 12, 20);
        var batches = new[]
        {
            Batch("SOON", new DateOnly(2027, 1, 5), null),
            Batch("LATER", new DateOnly(2027, 6, 1), null),
        };
        PickPolicyEngine.NearExpiry(batches, 30, today).Select(b => b.BatchCode)
            .Should().Equal("SOON");
    }
}

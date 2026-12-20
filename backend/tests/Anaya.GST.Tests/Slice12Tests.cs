using Anaya.GST.Application.Books;
using Anaya.GST.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>Slice 12 GST: GSTIN checksum validation, registration scheme,
/// 2B matching rule, summary payable/carried-forward, ITC eligibility
/// reversal + 180-day rule, placeholder provider NOT_CONFIGURED.</summary>
public sealed class Slice12Tests
{
    // 27AAPFU0939F1ZV is a documented-format example with valid checksum.
    private const string ValidGstin = "27AAPFU0939F1ZV";

    [Fact]
    public void Gstin_Validates_Checksum_And_State()
    {
        GstinValidator.IsValid(ValidGstin).Should().BeTrue();
        GstinValidator.StateCodeOf(ValidGstin).Should().Be("27");
        GstinValidator.IsValid("27AAPFU0939F1ZA").Should().BeFalse(); // checksum
        GstinValidator.IsValid("99AAPFU0939F1ZV").Should().BeFalse(); // state
        GstinValidator.IsValid("27AAPFU0939F1XV").Should().BeFalse(); // Z position
        GstinValidator.IsValid("SHORT").Should().BeFalse();
        GstinValidator.IsValid(null).Should().BeFalse();
        GstinValidator.IsValid(" 27aapfu0939f1zv ").Should().BeTrue();
    }

    [Fact]
    public void Registration_Scheme_And_Gstin_Guards()
    {
        var reg = GstRegistration.Create(ValidGstin, "Acme Retail", "COMPOSITION",
            new DateOnly(2026, 4, 1), true).Value!;
        reg.Scheme.Should().Be(GstRegistration.Composition);
        reg.StateCode.Should().Be("27");
        GstRegistration.Create("BAD", "X", "REGULAR", new DateOnly(2026, 4, 1), false)
            .IsFailure.Should().BeTrue();
        GstRegistration.Create(ValidGstin, "X", "EXEMPT", new DateOnly(2026, 4, 1), false)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ItcMatcher_Normalises_Invoice_And_Tolerance()
    {
        ItcMatcher.NormalizeInvoice(" inv-001 /A ").Should().Be("INV001A");
        var line = Gstr2bLine.Create("2026-12", ValidGstin, "inv1",
            new DateOnly(2026, 12, 1), 1000m, 90.25m, 90.25m, 0m, 0m, "k").Value!;
        ItcMatcher.Matches(ValidGstin, "INV-1", 180m, line).Should().BeTrue();
        ItcMatcher.Matches(ValidGstin, "INV-1", 175m, line).Should().BeFalse();
        ItcMatcher.Matches("29ABCDE1234F1Z5", "INV-1", 180m, line).Should().BeFalse();
    }

    [Fact]
    public void Summary_NetPayable_And_CarriedForward()
    {
        var payable = new GstrSummary(1000m, 90m, 90m, 0m, 0m, 0m, 0m, 100m, 0m);
        payable.OutputTax.Should().Be(180m);
        payable.NetPayable.Should().Be(80m);
        payable.ItcCarriedForward.Should().Be(0m);
        var carried = new GstrSummary(1000m, 90m, 90m, 0m, 0m, 0m, 0m, 300m, 50m);
        carried.NetItc.Should().Be(250m);
        carried.NetPayable.Should().Be(0m);
        carried.ItcCarriedForward.Should().Be(70m);
    }

    [Fact]
    public void ItcClaim_Eligibility_Reversal_And_180Day()
    {
        var claim = ItcClaim.Create(Guid.NewGuid(), 180m).Value!;
        claim.SetDetails(ValidGstin, "INV-1", new DateOnly(2026, 1, 1), 90m, 90m, 0m, "2026-01");
        claim.ReversalDueOn.Should().Be(new DateOnly(2026, 6, 30));
        claim.SetEligibility(ItcClaim.Blocked, "blocked credit").IsSuccess.Should().BeTrue();
        claim.Eligibility.Should().Be(ItcClaim.Blocked);
        claim.ReversalReason.Should().Be("blocked credit");
        claim.Reverse("blocked credit").IsSuccess.Should().BeTrue();
        claim.Status.Should().Be(ItcClaim.Reversed);
    }

    [Fact]
    public async Task PlaceholderProvider_NotConfigured_NeverInvents()
    {
        var provider = new NotConfiguredEInvoiceProvider();
        provider.Status.Should().Be("NOT_CONFIGURED");
        var (ok, _, error) = await provider.SubmitAsync("{}", default);
        ok.Should().BeFalse();
        error.Should().Contain("provider is configured");
    }

    [Fact]
    public void MismatchCase_Resolve_Accept()
    {
        var c = ItcMismatchCase.Create(null, null, ValidGstin, "INV-1", 10m, "diff");
        c.Resolve(Guid.NewGuid(), "fixed", false).IsSuccess.Should().BeTrue();
        c.Resolve(Guid.NewGuid(), "again", false).IsFailure.Should().BeTrue();
    }
}

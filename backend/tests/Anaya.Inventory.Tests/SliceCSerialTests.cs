using Anaya.Inventory.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>Slice C serial register domain rules.</summary>
public sealed class SliceCSerialTests
{
    [Fact]
    public void Create_NormalisesSerial_AndStartsInStock()
    {
        var unit = SerialUnit.Create(Guid.NewGuid(), " sn-001 ", null, null, null, null).Value!;
        unit.SerialNumber.Should().Be("SN-001");
        unit.Status.Should().Be(SerialUnit.InStock);
    }

    [Fact]
    public void Transition_SoldMustReturnBeforeRestock_ScrappedIsFinal()
    {
        var unit = SerialUnit.Create(Guid.NewGuid(), "SN-2", null, null, null, null).Value!;
        unit.Transition("SOLD", null, null, "BILL-1").IsSuccess.Should().BeTrue();
        unit.Transition("IN_STOCK", null, null, null).IsFailure.Should().BeTrue();
        unit.Transition("RETURNED", null, null, null).IsSuccess.Should().BeTrue();
        unit.Transition("SCRAPPED", null, null, null).IsSuccess.Should().BeTrue();
        unit.Transition("IN_STOCK", null, null, null).IsFailure.Should().BeTrue();
        unit.Transition("LOST", null, null, null).IsFailure.Should().BeTrue();
    }
}

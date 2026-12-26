using Anaya.Warehouse.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>Slice C bin hierarchy domain rules.</summary>
public sealed class SliceCBinHierarchyTests
{
    [Fact]
    public void Create_DefaultsToBin_AndAcceptsParentAndKind()
    {
        var wh = Guid.NewGuid(); var parent = Guid.NewGuid();
        var bin = StorageLocation.Create(wh, "A1-R2-B3", "A", null, parent, "bin").Value!;
        bin.Kind.Should().Be("BIN");
        bin.ParentLocationId.Should().Be(parent);
        StorageLocation.Create(wh, "Z1", null, null).Value!.Kind.Should().Be("BIN");
    }

    [Fact]
    public void Create_RejectsUnknownKind()
        => StorageLocation.Create(Guid.NewGuid(), "X", null, null, null, "PALLET")
            .IsFailure.Should().BeTrue();

    [Fact]
    public void SetParent_RejectsSelf()
    {
        var loc = StorageLocation.Create(Guid.NewGuid(), "B1", null, null).Value!;
        loc.SetParent(loc.Id, "BIN").IsFailure.Should().BeTrue();
        loc.SetParent(null, "ZONE").IsSuccess.Should().BeTrue();
        loc.Kind.Should().Be("ZONE");
    }
}

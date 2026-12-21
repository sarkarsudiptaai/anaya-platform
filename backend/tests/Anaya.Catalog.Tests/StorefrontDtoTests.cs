using Anaya.Catalog.Application;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>
/// C6/G2: the public storefront DTOs must never carry cost/internal
/// fields. Reflection guard so a future field addition is a conscious,
/// reviewed change to this allow-list.
/// </summary>
public sealed class StorefrontDtoTests
{
    [Fact]
    public void StorefrontProduct_HasOnlyPublicFields()
    {
        var properties = typeof(StorefrontProductResponse)
            .GetProperties().Select(p => p.Name).ToList();
        properties.Should().BeEquivalentTo(
            "Id", "SkuCode", "Name", "BrandName", "CategoryId", "CategoryName",
            "UnitLabel", "ImageUrl", "Description", "Barcode");
        properties.Should().NotContain(name =>
            name.Contains("Cost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Hsn", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tenant", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void StorefrontCategory_HasOnlyPublicFields()
    {
        typeof(StorefrontCategoryResponse).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo("Id", "Name", "ParentId", "SortOrder");
    }
}

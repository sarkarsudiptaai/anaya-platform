using Anaya.Orders.Application;
using Anaya.Orders.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// C6/G5 own-data pin: a storefront customer sees only orders whose
/// CustomerId is theirs; another customer's (or a B2B/guest) order is
/// not theirs and the handlers answer 404 for it.
/// </summary>
public sealed class StorefrontOwnershipTests
{
    [Fact]
    public void IsOwn_OnlyForTheOwningCustomer()
    {
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        var myOrder = Order.Create("ORD-1", Guid.NewGuid(), null, me, null,
            DateOnly.FromDateTime(DateTime.UtcNow), "idem-1").Value!;
        var theirOrder = Order.Create("ORD-2", Guid.NewGuid(), null, other, null,
            DateOnly.FromDateTime(DateTime.UtcNow), "idem-2").Value!;
        var guestOrder = Order.Create("ORD-3", Guid.NewGuid(), null, null, null,
            DateOnly.FromDateTime(DateTime.UtcNow), "idem-3").Value!;

        StorefrontOwnership.IsOwn(myOrder.CustomerId, me).Should().BeTrue();
        StorefrontOwnership.IsOwn(theirOrder.CustomerId, me).Should().BeFalse();
        StorefrontOwnership.IsOwn(guestOrder.CustomerId, me).Should().BeFalse();
        StorefrontOwnership.IsOwn(myOrder.CustomerId, Guid.Empty).Should().BeFalse();
    }
}

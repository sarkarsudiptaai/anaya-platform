// Static checks on the gateway's route table — no HTTP, no factory, no
// downstream services. These tests read the gateway's appsettings.json
// (the ReverseProxy section YARP loads) and GATEWAY_ROUTES.md (the
// human-readable table) from the template root and assert the two agree
// with each other and with the 17-service inventory.
//
// The route table is config, not code: adding a service is a config
// change, so the tests guard the config directly — a typo in a cluster
// address or a missing prefix strip would otherwise only surface at
// runtime, when a client calls through the gateway.
//
// Ground truth (read from appsettings.json + GATEWAY_ROUTES.md on
// 2026-12-04 — if the gateway changes, update this table AND the doc):
//   24 routes: identity-auth + identity-tenants-register (anonymous),
//     five narrow storefront routes (catalog/pricing/inventory/customer/
//     orders *-storefront, anonymous at the gateway — C6/G2-G5, services
//     validate the customer token where required), and
//     the 17 authenticated service routes (identity, catalog, pricing,
//     procurement, production, inventory, warehouse, pos, orders,
//     returns, customer, finance, gst, planning, exceptions, reporting,
//     integration).
//   17 clusters, one per service, address http://<service>-api:<port>/
//     on the docker-compose DNS name — never localhost.
//   Every route carries a PathRemovePrefix transform for its own prefix.

using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Anaya.Gateway.Tests;

/// <summary>
/// Static verification of the YARP route table in the gateway's
/// appsettings.json against GATEWAY_ROUTES.md and the service inventory.
/// </summary>
public sealed class RouteTableTests
{
    // (RouteId, ClusterId, PublicPrefix, ClusterAddress)
    private static readonly (string RouteId, string ClusterId, string Prefix, string Address)[] ExpectedRoutes =
    {
        ("identity", "identity", "/identity", "http://identity-api:5001/"),
        ("catalog", "catalog", "/catalog", "http://catalog-api:5002/"),
        ("pricing", "pricing", "/pricing", "http://pricing-api:5003/"),
        ("procurement", "procurement", "/procurement", "http://procurement-api:5004/"),
        ("production", "production", "/production", "http://production-api:5005/"),
        ("inventory", "inventory", "/inventory", "http://inventory-api:5006/"),
        ("warehouse", "warehouse", "/warehouse", "http://warehouse-api:5007/"),
        ("pos", "pos", "/pos", "http://pos-api:5008/"),
        ("orders", "orders", "/orders", "http://orders-api:5009/"),
        ("returns", "returns", "/returns", "http://returns-api:5010/"),
        ("customer", "customer", "/customer", "http://customer-api:5011/"),
        ("finance", "finance", "/finance", "http://finance-api:5012/"),
        ("gst", "gst", "/gst", "http://gst-api:5013/"),
        ("planning", "planning", "/planning", "http://planning-api:5014/"),
        ("exceptions", "exceptions", "/exceptions", "http://exceptions-api:5015/"),
        ("reporting", "reporting", "/reporting", "http://reporting-api:5016/"),
        ("integration", "integration", "/integration", "http://integration-api:5017/"),
    };

    // Anonymous routes — no AuthorizationPolicy: the two Identity routes
    // plus the five narrow storefront routes (C6/G2-G5).
    private static readonly string[] AnonymousRouteIds =
    {
        "identity-auth", "identity-tenants-register",
        "catalog-storefront", "pricing-storefront", "inventory-storefront",
        "customer-storefront", "orders-storefront",
    };

    [Fact]
    public void ReverseProxy_HasExactlyTwentyFourRoutes()
    {
        var routes = LoadReverseProxy().GetProperty("Routes");

        // 17 authenticated service routes + 2 anonymous Identity routes
        // + 5 anonymous storefront routes (C6/G2-G5).
        routes.EnumerateObject().Count().Should().Be(24);
    }

    [Fact]
    public void ReverseProxy_HasExactlySeventeenClusters()
    {
        var clusters = LoadReverseProxy().GetProperty("Clusters");

        clusters.EnumerateObject().Count().Should().Be(17);
    }

    [Theory]
    [InlineData("identity", "http://identity-api:5001/")]
    [InlineData("catalog", "http://catalog-api:5002/")]
    [InlineData("pricing", "http://pricing-api:5003/")]
    [InlineData("procurement", "http://procurement-api:5004/")]
    [InlineData("production", "http://production-api:5005/")]
    [InlineData("inventory", "http://inventory-api:5006/")]
    [InlineData("warehouse", "http://warehouse-api:5007/")]
    [InlineData("pos", "http://pos-api:5008/")]
    [InlineData("orders", "http://orders-api:5009/")]
    [InlineData("returns", "http://returns-api:5010/")]
    [InlineData("customer", "http://customer-api:5011/")]
    [InlineData("finance", "http://finance-api:5012/")]
    [InlineData("gst", "http://gst-api:5013/")]
    [InlineData("planning", "http://planning-api:5014/")]
    [InlineData("exceptions", "http://exceptions-api:5015/")]
    [InlineData("reporting", "http://reporting-api:5016/")]
    [InlineData("integration", "http://integration-api:5017/")]
    public void ClusterAddress_UsesComposeDnsName_NotLocalhost(string clusterId, string expectedAddress)
    {
        var clusters = LoadReverseProxy().GetProperty("Clusters");

        var cluster = clusters.GetProperty(clusterId);
        var destinations = cluster.GetProperty("Destinations");
        destinations.EnumerateObject().Count().Should().Be(1);

        var address = destinations.EnumerateObject().First().Value
            .GetProperty("Address").GetString();

        // The gateway runs in the same docker network as the services:
        // the address must be the compose DNS name, never localhost
        // (localhost from inside the gateway container is the gateway
        // itself, not the service).
        address.Should().Be(expectedAddress);
        address.Should().NotContain("localhost");
        address.Should().Contain("-api:");
    }

    [Fact]
    public void EveryRoute_StripsItsPrefix()
    {
        var routes = LoadReverseProxy().GetProperty("Routes");

        foreach (var route in routes.EnumerateObject())
        {
            var expectedPrefix = ExpectedPrefixFor(route.Name);
            var transforms = route.Value.GetProperty("Transforms");

            transforms.EnumerateArray()
                .Select(t => t.TryGetProperty("PathRemovePrefix", out var p)
                    ? p.GetString()
                    : null)
                .Should().Contain(expectedPrefix,
                    because: $"route '{route.Name}' must strip its own prefix " +
                             $"so the downstream service sees its routes unchanged");
        }
    }

    [Fact]
    public void AuthenticatedRoutes_RequireAuthenticatedUser()
    {
        var routes = LoadReverseProxy().GetProperty("Routes");

        foreach (var route in routes.EnumerateObject())
        {
            if (AnonymousRouteIds.Contains(route.Name))
            {
                // Anonymous routes must carry NO AuthorizationPolicy —
                // there is no staff token (storefront services validate
                // the customer token themselves where required).
                route.Value.TryGetProperty("AuthorizationPolicy", out _)
                    .Should().BeFalse(
                        because: $"route '{route.Name}' is anonymous by design");
            }
            else
            {
                route.Value.GetProperty("AuthorizationPolicy").GetString()
                    .Should().Be("AuthenticatedUser",
                        because: $"route '{route.Name}' must require a valid JWT");
            }
        }
    }

    [Fact]
    public void RouteOrder_AnonymousIdentityRoutesComeFirst()
    {
        // YARP matches routes in the order listed in appsettings.json.
        // The two anonymous Identity routes must precede the general
        // /identity/{**catch-all} route, or it would swallow login/
        // refresh and tenant registration before they were reached.
        var routeIds = LoadReverseProxy().GetProperty("Routes")
            .EnumerateObject().Select(r => r.Name).ToList();

        routeIds.IndexOf("identity-auth").Should()
            .BeLessThan(routeIds.IndexOf("identity"));
        routeIds.IndexOf("identity-tenants-register").Should()
            .BeLessThan(routeIds.IndexOf("identity"));
        // Storefront routes must precede their general authenticated routes.
        foreach (var service in new[]
                 { "catalog", "pricing", "inventory", "customer", "orders" })
        {
            routeIds.IndexOf($"{service}-storefront").Should()
                .BeLessThan(routeIds.IndexOf(service));
        }
    }

    [Fact]
    public void RouteTable_MatchesGatewayRoutesDoc()
    {
        // GATEWAY_ROUTES.md is the human-readable table; appsettings.json
        // is what YARP loads. The two must agree row for row, or the doc
        // lies about what the gateway does.
        var docPath = Path.Combine(FindTemplateRoot(), "GATEWAY_ROUTES.md");
        File.Exists(docPath).Should().BeTrue(
            because: "GATEWAY_ROUTES.md documents the gateway's route table");
        var doc = File.ReadAllText(docPath);

        foreach (var (routeId, _, prefix, address) in ExpectedRoutes)
        {
            doc.Should().Contain($"`{prefix}/*`",
                because: $"the doc must list the {routeId} prefix row");
            doc.Should().Contain($"`{address}`",
                because: $"the doc must list the {routeId} cluster address");
        }

        doc.Should().Contain("`/identity/api/auth/*`",
            because: "the doc must list the anonymous auth row");
        doc.Should().Contain("`POST /identity/api/tenants`",
            because: "the doc must list the anonymous tenant-registration row");
    }

    private static string ExpectedPrefixFor(string routeId) =>
        routeId switch
        {
            "identity-auth" => "/identity",
            "identity-tenants-register" => "/identity",
            "catalog-storefront" => "/catalog",
            "pricing-storefront" => "/pricing",
            "inventory-storefront" => "/inventory",
            "customer-storefront" => "/customer",
            "orders-storefront" => "/orders",
            _ => ExpectedRoutes.First(r => r.RouteId == routeId).Prefix,
        };

    private static JsonElement LoadReverseProxy()
    {
        var appsettingsPath = Path.Combine(
            FindTemplateRoot(), "src", "Services", "Gateway", "Anaya.Gateway", "appsettings.json");
        File.Exists(appsettingsPath).Should().BeTrue(
            because: "the gateway's appsettings.json carries the YARP route table");

        // appsettings.json carries // comments — JsonDocument rejects them
        // unless comment handling is skipped.
        using var doc = JsonDocument.Parse(
            File.ReadAllText(appsettingsPath),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        return doc.RootElement.GetProperty("ReverseProxy").Clone();
    }

    /// <summary>
    /// Walks up from the test assembly's output directory until it finds
    /// the folder containing Anaya.sln — the template root. Works both
    /// under `dotnet test` and from an IDE, wherever the working
    /// directory is.
    /// </summary>
    private static string FindTemplateRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Anaya.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            "Could not find Anaya.sln walking up from " + AppContext.BaseDirectory);
    }
}

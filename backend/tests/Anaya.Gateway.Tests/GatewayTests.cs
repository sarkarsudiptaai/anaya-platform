// Dependency: WebApplicationFactory<Program> needs the Gateway's
// Program class to be public and partial — the gateway project ends with:
//     public partial class Program { }
// If that line is missing, this file will not compile.
//
// The gateway is a YARP reverse proxy (port 5000), not a service: no
// database, no domain/application layers, no outbox/inbox, no consumers,
// no events. These tests prove the two things that matter at the edge:
//   1. Auth is enforced BEFORE anything is forwarded — an anonymous call
//      to any authenticated prefix is 401, never a forward.
//   2. A valid token passes gateway auth regardless of its `perm` claims —
//      the gateway checks authentication only; each downstream service
//      enforces its own permission policies. In this VM no downstream
//      service runs, so a passed-through call fails at the proxy with
//      502 (destination unreachable); that 502 is the proof the request
//      got PAST auth and the gateway tried to forward it. Authenticated
//      forwarding to a LIVE downstream is unproven here — see README.md
//      and GATEWAY_ROUTES.md; it needs all 17 services running.
//
// The two anonymous Identity routes (login/refresh and tenant
// registration) must stay public — there is no token yet. They are tested
// separately: anonymous POSTs there also reach the proxy (502), proving
// they route without auth. The general /identity/{**catch-all} route is
// authenticated, so the identity case in the 401 loop uses a path outside
// both anonymous routes (GET /identity/api/ping).
//
// Tokens are minted the way Identity's JwtTokenService does (HMAC-SHA256,
// sub + tenant_id + email + repeated perm claims), signed with the test
// key the factory configures the gateway to validate. The gateway never
// mints tokens in production — this is test-only.

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Anaya.Gateway.Tests;

/// <summary>
/// End-to-end HTTP tests for the Anaya Gateway, running the real YARP
/// application in memory. No database is involved (the gateway has none),
/// so no fixture and no DB-gated tests exist in this project.
/// </summary>
public sealed class GatewayTests : IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-identity";
    private const string TestAudience = "anaya-services";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TestTenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly GatewayApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetHealth_Returns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetHealthReady_Returns200()
    {
        // The gateway has no database and checks NOTHING downstream:
        // readiness is 200 while the gateway itself is up, even with
        // every downstream service down.
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("catalog")]
    [InlineData("pricing")]
    [InlineData("procurement")]
    [InlineData("production")]
    [InlineData("inventory")]
    [InlineData("warehouse")]
    [InlineData("pos")]
    [InlineData("orders")]
    [InlineData("returns")]
    [InlineData("customer")]
    [InlineData("finance")]
    [InlineData("gst")]
    [InlineData("planning")]
    [InlineData("exceptions")]
    [InlineData("reporting")]
    [InlineData("integration")]
    public async Task Anonymous_EveryAuthenticatedPrefix_Returns401(string prefix)
    {
        // One test per service prefix — this loop is the proof that all
        // 17 authenticated routes exist AND are all auth-protected. The
        // path is under the prefix but outside both anonymous Identity
        // routes, so /identity/api/ping hits the general identity route.
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/{prefix}/api/ping");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_IdentityAuthLogin_Returns502()
    {
        // POST /identity/api/auth/login is anonymous by design (there is
        // no token yet). The 502 proves the call was NOT challenged and
        // the gateway tried to forward it — the destination is simply
        // unreachable in this VM. A 401 here would mean the anonymous
        // route is broken.
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/identity/api/auth/login", new { authorizationCode = "x", redirectUri = "y" });

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task Anonymous_IdentityTenantRegister_Returns502()
    {
        // POST /identity/api/tenants is the other anonymous route (tenant
        // self-registration). Only POST is anonymous — GET on the same path
        // is covered by the 401 loop above (identity case).
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/identity/api/tenants", new { name = "Test Tenant" });

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task AuthenticatedTokenWithoutPermissions_ForwardsInsteadOf401()
    {
        // The gateway checks authentication ONLY — it never reads `perm`
        // claims. A valid token with no permissions at all must pass
        // gateway auth; the downstream service would enforce its own
        // policy from there. In this VM the forward fails at the proxy
        // (502, destination unreachable), which is exactly the proof the
        // request got past auth. A 401 or 403 here would mean the gateway
        // is wrongly enforcing permissions.
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/catalog/api/brands");

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task InvalidToken_Returns401()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "this-is-not-a-token");

        var response = await client.GetAsync("/catalog/api/brands");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnknownPrefix_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/unknown/api/test");

        // No YARP route matches, and there is no fallback endpoint —
        // even an authenticated call to an unknown prefix is 404.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Root_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken());
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the gateway to
    /// validate. Called with no permissions by default — the gateway
    /// must not care about them.
    /// </summary>
    private string CreateAccessToken(params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, TestUserId.ToString()),
            new("tenant_id", TestTenantId.ToString()),
            new(JwtRegisteredClaimNames.Email, "test@anaya.local"),
        };
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(15),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class GatewayApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                // In-memory overrides win over appsettings.json, whose
                // Jwt:SigningKey is intentionally empty (the gateway fails
                // fast at startup without a 32+ char key). Issuer and
                // audience match appsettings.json ("anaya-identity" /
                // "anaya-services"); the key must match the one the
                // tokens above are signed with.
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:Issuer"] = TestIssuer,
                    ["Jwt:Audience"] = TestAudience,
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                });
            });
        }
    }
}

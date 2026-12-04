// Dependency: WebApplicationFactory<Program> needs the Catalog API's Program
// class to be public and partial — the API project ends with:
//     public partial class Program { }
// If that line is missing, this file will not compile.

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>
/// End-to-end HTTP tests for the Catalog API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED in v2
/// (blueprint §8: JWT bearer validation + a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api validates —
/// so no Identity service or Keycloak is needed: Catalog only validates
/// Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Catalog  = CATALOG_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId   = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteCatalogDataAsync below) can remove them.
///
/// VERIFIED endpoint surface (read from Anaya.Catalog.Api on 2026-12-04:
/// route paths are identical to the v1 minimal-API routes; controllers copy
/// Identity's ApiControllerBase):
///   GET  /api/categories, /api/brands, /api/uoms, /api/skus,
///        /api/tax-slabs, /api/hsn, /api/variant-groups
///        → 200, body { items, page, pageSize, total } (catalog.read)
///   GET  /api/categories/{id}, /api/skus/{id}, ... → 200 (catalog.read)
///   POST /api/categories, /api/brands, /api/uoms, /api/skus,
///        /api/tax-slabs, /api/hsn, /api/variant-groups
///        → 201, body is the response DTO (catalog.write)
///   PUT  /api/categories/{id}, /api/brands/{id}, /api/uoms/{id},
///        /api/skus/{id} → 200 (catalog.write)
///   DELETE /api/categories/{id}, /api/brands/{id}, /api/uoms/{id}
///        → 204 on success (catalog.write); 409 when in use
///   POST /api/skus/{id}/deactivate → 200 (catalog.write)
///   GET  /api/skus/{id}/uoms, POST /api/skus/{id}/uoms
///   GET  /api/variant-groups/{id}/variants,
///        POST /api/variant-groups/{id}/variants
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the v1 *Request records (CreateCategoryRequest,
///   CreateSkuRequest, ...), camelCase JSON, exactly as the exit-check
///   Swagger flow sends them.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class CatalogApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    private readonly TestFixture _fixture;
    private readonly CatalogApiFactory _factory;

    public CatalogApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new CatalogApiFactory(fixture);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetHealth_Returns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetHealthReady_WithoutDatabase_Returns503()
    {
        using var factory = new UnreachableDbFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task GetCategories_Anonymous_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/categories");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateCategory_Anonymous_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/categories", new
        {
            code = $"CAT-{Guid.NewGuid():N}",
            name = "Test Category",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateCategory_WithReadOnlyToken_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("catalog.read"));

        var response = await client.PostAsJsonAsync("/api/categories", new
        {
            code = $"CAT-{Guid.NewGuid():N}",
            name = "Test Category",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [RequiresPostgres]
    public async Task GetCategories_WithReadWriteToken_Returns200Envelope()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/api/categories?page=1&pageSize=20");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.TryGetProperty("items", out var items).Should().BeTrue();
        items.ValueKind.Should().Be(JsonValueKind.Array);
        body.GetProperty("page").GetInt32().Should().Be(1);
        body.GetProperty("pageSize").GetInt32().Should().Be(20);
        body.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }

    [RequiresPostgres]
    public async Task FullFlow_CreateUom_Category_Sku_ThenGetSkuAndOutboxRow()
    {
        // Mirrors the exit-check Swagger flow: UoM → category → SKU.
        using var client = AuthenticatedClient();

        try
        {
            var uomCode = $"UOM-{Guid.NewGuid():N}";
            var uomResponse = await client.PostAsJsonAsync("/api/uoms", new
            {
                code = uomCode,
                name = "Each",
                isBase = true,
            });
            uomResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var uom = await uomResponse.Content.ReadFromJsonAsync<JsonElement>();
            var uomId = uom.GetProperty("id").GetGuid();
            uom.GetProperty("code").GetString().Should().Be(uomCode);

            var categoryCode = $"CAT-{Guid.NewGuid():N}";
            var categoryResponse = await client.PostAsJsonAsync("/api/categories", new
            {
                code = categoryCode,
                name = "Test Category",
            });
            categoryResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var category = await categoryResponse.Content.ReadFromJsonAsync<JsonElement>();
            var categoryId = category.GetProperty("id").GetGuid();

            var skuCode = $"SKU-{Guid.NewGuid():N}";
            var skuResponse = await client.PostAsJsonAsync("/api/skus", new
            {
                skuCode,
                name = "Colgate Toothpaste 100g",
                categoryId,
                baseUomId = uomId,
                makeOrBuy = "BUY",
            });
            skuResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var sku = await skuResponse.Content.ReadFromJsonAsync<JsonElement>();
            var skuId = sku.GetProperty("id").GetGuid();
            skuId.Should().NotBe(Guid.Empty);
            sku.GetProperty("skuCode").GetString().Should().Be(skuCode);
            sku.GetProperty("isActive").GetBoolean().Should().BeTrue();

            var getResponse = await client.GetAsync($"/api/skus/{skuId}");
            getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var fetched = await getResponse.Content.ReadFromJsonAsync<JsonElement>();
            fetched.GetProperty("id").GetGuid().Should().Be(skuId);
            fetched.GetProperty("name").GetString().Should().Be("Colgate Toothpaste 100g");

            // The outbox row for the created SKU must carry the SKU's own
            // id as aggregate id — the Guid.Empty regression (spec §2)
            // proven end-to-end through the real DbContext. Status is NOT
            // asserted: the relay worker may already have flipped the row
            // to PUBLISHED by the time this query runs.
            var outboxCount = await CountOutboxRowsAsync(
                skuId, "CatalogSkuCreated");
            outboxCount.Should().Be(1);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateSku_WithUnknownCategory_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/skus", new
        {
            skuCode = $"SKU-{Guid.NewGuid():N}",
            name = "Unknown category SKU",
            categoryId = Guid.NewGuid(),
            baseUomId = Guid.NewGuid(),
            makeOrBuy = "BUY",
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task CreateCategory_WithDuplicateCode_Returns409()
    {
        using var client = AuthenticatedClient();
        var code = $"CAT-{Guid.NewGuid():N}";

        try
        {
            var first = await client.PostAsJsonAsync("/api/categories", new
            {
                code,
                name = "First Category",
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);

            var second = await client.PostAsJsonAsync("/api/categories", new
            {
                code,
                name = "Second Category",
            });

            second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetSkuById_WithUnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync($"/api/skus/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [RequiresPostgres]
    public async Task ListSkus_ReturnsPagedEnvelope()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/api/skus?page=1&pageSize=20");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.TryGetProperty("items", out var items).Should().BeTrue();
        items.ValueKind.Should().Be(JsonValueKind.Array);
        body.GetProperty("page").GetInt32().Should().Be(1);
        body.GetProperty("pageSize").GetInt32().Should().Be(20);
        body.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }

    [RequiresPostgres]
    public async Task DeactivateSku_SetsIsActiveFalse()
    {
        using var client = AuthenticatedClient();

        try
        {
            var (categoryId, uomId) = await CreateCategoryAndUomAsync(client);
            var skuId = await CreateSkuAsync(client, categoryId, uomId);

            var response = await client.PostAsync(
                $"/api/skus/{skuId}/deactivate", content: null);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("isActive").GetBoolean().Should().BeFalse();
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteCategory_UsedBySku_Returns409()
    {
        using var client = AuthenticatedClient();

        try
        {
            var (categoryId, uomId) = await CreateCategoryAndUomAsync(client);
            await CreateSkuAsync(client, categoryId, uomId);

            var response = await client.DeleteAsync($"/api/categories/{categoryId}");

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteUom_UsedAsSkuBaseUnit_Returns409()
    {
        using var client = AuthenticatedClient();

        try
        {
            var (categoryId, uomId) = await CreateCategoryAndUomAsync(client);
            await CreateSkuAsync(client, categoryId, uomId);

            var response = await client.DeleteAsync($"/api/uoms/{uomId}");

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteBrand_UsedBySku_Returns409()
    {
        using var client = AuthenticatedClient();

        try
        {
            var (categoryId, uomId) = await CreateCategoryAndUomAsync(client);
            var brandResponse = await client.PostAsJsonAsync("/api/brands", new
            {
                name = $"Brand-{Guid.NewGuid():N}",
            });
            brandResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var brand = await brandResponse.Content.ReadFromJsonAsync<JsonElement>();
            var brandId = brand.GetProperty("id").GetGuid();
            await CreateSkuAsync(client, categoryId, uomId, brandId);

            var response = await client.DeleteAsync($"/api/brands/{brandId}");

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteCategory_WhenUnused_Returns204()
    {
        using var client = AuthenticatedClient();

        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/categories", new
            {
                code = $"CAT-{Guid.NewGuid():N}",
                name = "Delete me",
            });
            createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
            var id = created.GetProperty("id").GetGuid();

            var deleteResponse = await client.DeleteAsync($"/api/categories/{id}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var getResponse = await client.GetAsync($"/api/categories/{id}");
            getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateSkuVariant_DuplicateAttribute_Returns409()
    {
        // The handler relies on the database unique constraint for this
        // one (no ExistsAsync check), so it can only be proven against
        // real PostgreSQL — the in-memory handler fakes never throw on
        // a duplicate. First create → 201, same group + SKU + attribute
        // again → 409.
        using var client = AuthenticatedClient();

        try
        {
            var (categoryId, uomId) = await CreateCategoryAndUomAsync(client);
            var skuId = await CreateSkuAsync(client, categoryId, uomId);

            var groupResponse = await client.PostAsJsonAsync("/api/variant-groups", new
            {
                name = $"Size-{Guid.NewGuid():N}",
                description = (string?)null,
            });
            groupResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var group = await groupResponse.Content.ReadFromJsonAsync<JsonElement>();
            var groupId = group.GetProperty("id").GetGuid();

            var first = await client.PostAsJsonAsync(
                $"/api/variant-groups/{groupId}/variants", new
                {
                    skuId,
                    attributeName = "Size",
                    attributeValue = "100g",
                });
            first.StatusCode.Should().Be(HttpStatusCode.Created);

            var second = await client.PostAsJsonAsync(
                $"/api/variant-groups/{groupId}/variants", new
                {
                    skuId,
                    attributeName = "Size",
                    attributeValue = "200g",
                });

            second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCatalogDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("catalog.read", "catalog.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Catalog never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues.
    /// </summary>
    private string CreateAccessToken(params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()),
            new("tenant_id", _fixture.TenantId.ToString()),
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

    private static async Task<(Guid CategoryId, Guid UomId)> CreateCategoryAndUomAsync(
        HttpClient client)
    {
        var categoryResponse = await client.PostAsJsonAsync("/api/categories", new
        {
            code = $"CAT-{Guid.NewGuid():N}",
            name = "Test Category",
        });
        categoryResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var category = await categoryResponse.Content.ReadFromJsonAsync<JsonElement>();
        var categoryId = category.GetProperty("id").GetGuid();

        var uomResponse = await client.PostAsJsonAsync("/api/uoms", new
        {
            code = $"UOM-{Guid.NewGuid():N}",
            name = "Each",
            isBase = true,
        });
        uomResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var uom = await uomResponse.Content.ReadFromJsonAsync<JsonElement>();
        var uomId = uom.GetProperty("id").GetGuid();

        return (categoryId, uomId);
    }

    private static async Task<Guid> CreateSkuAsync(
        HttpClient client, Guid categoryId, Guid uomId, Guid? brandId = null)
    {
        var skuResponse = await client.PostAsJsonAsync("/api/skus", new
        {
            skuCode = $"SKU-{Guid.NewGuid():N}",
            name = "Test SKU",
            categoryId,
            brandId,
            baseUomId = uomId,
            makeOrBuy = "BUY",
        });
        skuResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var sku = await skuResponse.Content.ReadFromJsonAsync<JsonElement>();
        return sku.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Counts outbox rows for one aggregate id and event type, through a
    /// direct connection (not through the API).
    /// </summary>
    private async Task<long> CountOutboxRowsAsync(Guid aggregateId, string eventType)
    {
        var connectionString = Environment.GetEnvironmentVariable("CATALOG_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return -1;
        }

        using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM catalog.outbox_events " +
            "WHERE tenant_id = @t AND aggregate_id = @a AND event_type = @e",
            connection);
        command.Parameters.AddWithValue("t", _fixture.TenantId);
        command.Parameters.AddWithValue("a", aggregateId);
        command.Parameters.AddWithValue("e", eventType);
        var count = await command.ExecuteScalarAsync();
        return (long)count!;
    }

    /// <summary>
    /// Deletes every row belonging to one tenant, FK-safe order. The
    /// fixture's Dispose only covers rows stamped with the fixture tenant
    /// id — this is the same set, called eagerly so one test's rows never
    /// leak into the next test's counts.
    /// </summary>
    private static async Task DeleteCatalogDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("CATALOG_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            string[] tables =
            {
                "sku_variants",
                "sku_uom_conversions",
                "skus",
                "variant_groups",
                "categories",
                "brands",
                "uoms",
                "tax_slabs",
                "hsn_masters",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM catalog.{table} WHERE tenant_id = @t", connection);
                    command.Parameters.AddWithValue("t", tenantId);
                    await command.ExecuteNonQueryAsync();
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from here.
        }
    }

    /// <summary>
    /// The test web host, with the connection string, tenant and JWT
    /// values overridden in memory so the real Program starts against the
    /// test database. The connection-string override is only added when
    /// CATALOG_TEST_CONNECTION is set, so the no-database health and
    /// auth tests can run without it.
    /// </summary>
    private sealed class CatalogApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public CatalogApiFactory(TestFixture fixture)
        {
            _fixture = fixture;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                var overrides = new Dictionary<string, string?>
                {
                    ["Tenancy:DefaultTenantId"] = _fixture.TenantId.ToString(),
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:Issuer"] = TestIssuer,
                    ["Jwt:Audience"] = TestAudience,
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                };

                var connectionString =
                    Environment.GetEnvironmentVariable("CATALOG_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Catalog"] = connectionString;
                }

                config.AddInMemoryCollection(overrides);
            });
        }
    }

    /// <summary>
    /// The same app pointed at a database that can never answer
    /// (loopback port 1 refuses immediately), so /health/ready must
    /// report 503. No real PostgreSQL needed.
    /// </summary>
    private sealed class UnreachableDbFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Catalog"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_catalog;Username=postgres;Password=postgres;Timeout=2;CommandTimeout=2",
                    ["Tenancy:DefaultTenantId"] = Guid.NewGuid().ToString(),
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

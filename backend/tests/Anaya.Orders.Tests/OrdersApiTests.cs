// Dependency: WebApplicationFactory<Program> needs the Orders API's
// Program class to be public and partial — the API project ends with:
//     public partial class Program { }
// If that line is missing, this file will not compile.

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Anaya.Orders.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// End-to-end HTTP tests for the Orders API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Orders only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Orders   = ORDERS_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteOrdersDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole order lifecycle over HTTP:
/// channel → B2B customer → order → line → credit check → confirm →
/// allocate → fulfilment → line → picked → packed → dispatch → delivery
/// → in-transit → delivered → order delivered → close, checking the
/// outbox rows at the end.
///
/// VERIFIED endpoint surface (read from Anaya.Orders.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/channels, /api/b2b-customers, /api/orders,
///        /api/credit-checks, /api/fulfilments, /api/deliveries → 200, body
///        { items, page, pageSize, total } (orders.read)
///   GET  /api/channels/{id}, /api/b2b-customers/{id}, /api/orders/{id},
///        /api/credit-checks/{id}, /api/fulfilments/{id},
///        /api/deliveries/{id} → 200 (orders.read)
///   GET  /api/orders/{id}/lines, /api/fulfilments/{id}/lines → 200
///        (orders.read)
///   POST /api/channels, /api/b2b-customers, /api/orders,
///        /api/credit-checks, /api/fulfilments, /api/deliveries → 201,
///        body is the response DTO (orders.write)
///   POST /api/orders/{id}/lines, /api/fulfilments/{id}/lines → 200
///        (orders.write)
///   DELETE /api/orders/{id}/lines/{lineId},
///          /api/fulfilments/{id}/lines/{lineId} → 204 (orders.write)
///   PUT  /api/channels/{id}, /api/b2b-customers/{id} → 200 (orders.write)
///   DELETE /api/channels/{id}, /api/b2b-customers/{id} → 204 (orders.write)
///   POST /api/b2b-customers/{id}/block, /unblock → 200 (orders.write)
///   POST /api/orders/{id}/confirm, /allocate, /picked, /packed,
///        /dispatched, /delivered, /close, /cancel → 200 (orders.write)
///   POST /api/fulfilments/{id}/picked, /packed, /dispatch, /delivered,
///        /cancel → 200 (orders.write)
///   POST /api/deliveries/{id}/in-transit, /delivered, /failed → 200
///        (orders.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Channel codes are globally
///   unique per the DDL and order numbers / idempotency keys are unique
///   too, so every test uses a Guid suffix.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class OrdersApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly OrdersApiFactory _factory;

    public OrdersApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new OrdersApiFactory(fixture);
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
    public async Task Anonymous_ListOrders_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/orders");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListChannels_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/channels");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateChannel_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("orders.read"));

        var response = await client.PostAsJsonAsync("/api/channels", new
        {
            code = "B2B",
            name = "Wholesale",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateChannel_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // An empty code fails validation before any handler touches the
        // database.
        var response = await client.PostAsJsonAsync("/api/channels", new
        {
            code = "",
            name = "Wholesale",
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetChannel_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/channels/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetOrder_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/orders/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();

        try
        {
            foreach (var path in new[]
            {
                "/api/channels", "/api/b2b-customers", "/api/orders",
                "/api/credit-checks", "/api/fulfilments", "/api/deliveries",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var body = await response.Content.ReadFromJsonAsync<JsonElement>();
                body.GetProperty("items").ValueKind.Should().Be(JsonValueKind.Array);
                body.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
            }
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_ChannelCustomerOrderCheckConfirmAllocateFulfilDispatchDeliverClose()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();

        try
        {
            // Channel.
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "B2B-" + suffix,
                name = "Wholesale",
            });
            channelResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            // A duplicate channel code: 409.
            var duplicateChannel = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "B2B-" + suffix,
                name = "Wholesale again",
            });
            duplicateChannel.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // B2B customer, credit limit 100000.
            var customerResponse = await client.PostAsJsonAsync("/api/b2b-customers", new
            {
                code = "CUST-" + suffix,
                legalName = "Acme Traders",
                gstin = (string?)null,
                creditLimit = 100000m,
                paymentTerms = "NET30",
            });
            customerResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>();
            var customerId = customer.GetProperty("id").GetGuid();
            customer.GetProperty("status").GetString().Should().Be("ACTIVE");
            customer.GetProperty("creditUsed").GetDecimal().Should().Be(0m);

            // Order, DRAFT, total 0.
            var orderResponse = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = customerId,
                customerId = (Guid?)null,
                storeId,
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            orderResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            var orderId = order.GetProperty("id").GetGuid();
            order.GetProperty("status").GetString().Should().Be("DRAFT");
            order.GetProperty("totalAmount").GetDecimal().Should().Be(0m);

            // Confirming a B2B order with no credit check: 400.
            var confirmEarly = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirmEarly.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // One line: 2 × 100 = 200.
            var line = await client.PostAsJsonAsync($"/api/orders/{orderId}/lines", new
            {
                skuId,
                qtyOrdered = 2m,
                unitPrice = 100m, taxRatePercent = 18m, hsnCode = "0401",
            });
            line.StatusCode.Should().Be(HttpStatusCode.OK);
            var lineBody = await line.Content.ReadFromJsonAsync<JsonElement>();
            var lineId = lineBody.GetProperty("id").GetGuid();
            lineBody.GetProperty("lineTotal").GetDecimal().Should().Be(200m);

            var orderAfterLine = await client.GetAsync($"/api/orders/{orderId}");
            var orderAfterLineBody = await orderAfterLine.Content.ReadFromJsonAsync<JsonElement>();
            orderAfterLineBody.GetProperty("totalAmount").GetDecimal().Should().Be(200m);

            // Credit check: APPROVED (200 fits the unused 100000).
            var checkResponse = await client.PostAsJsonAsync("/api/credit-checks", new
            {
                orderId,
                requestedAmount = (decimal?)null,
            });
            checkResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var check = await checkResponse.Content.ReadFromJsonAsync<JsonElement>();
            check.GetProperty("result").GetString().Should().Be("APPROVED");
            check.GetProperty("requestedAmount").GetDecimal().Should().Be(200m);

            // Confirm: reserves the 200 against the customer's credit.
            var confirmed = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
            var confirmedBody = await confirmed.Content.ReadFromJsonAsync<JsonElement>();
            confirmedBody.GetProperty("status").GetString().Should().Be("CONFIRMED");

            var customerAfterConfirm = await client.GetAsync($"/api/b2b-customers/{customerId}");
            var customerAfterConfirmBody = await customerAfterConfirm.Content.ReadFromJsonAsync<JsonElement>();
            customerAfterConfirmBody.GetProperty("creditUsed").GetDecimal().Should().Be(200m);

            // Confirming again: 400.
            var confirmAgain = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirmAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Allocate: the line is fully allocated.
            var allocated = await client.PostAsync($"/api/orders/{orderId}/allocate", null);
            allocated.StatusCode.Should().Be(HttpStatusCode.OK);
            var allocatedBody = await allocated.Content.ReadFromJsonAsync<JsonElement>();
            allocatedBody.GetProperty("status").GetString().Should().Be("ALLOCATED");

            var lines = await client.GetAsync($"/api/orders/{orderId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            linesBody.GetProperty("total").GetInt32().Should().Be(1);
            linesBody.GetProperty("items")[0].GetProperty("qtyAllocated").GetDecimal().Should().Be(2m);

            // Fulfilment for the order.
            var fulfilmentResponse = await client.PostAsJsonAsync("/api/fulfilments", new
            {
                orderId,
                warehouseId = (Guid?)null,
            });
            fulfilmentResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var fulfilment = await fulfilmentResponse.Content.ReadFromJsonAsync<JsonElement>();
            var fulfilmentId = fulfilment.GetProperty("id").GetGuid();
            fulfilment.GetProperty("status").GetString().Should().Be("DRAFT");

            var fulfilmentLine = await client.PostAsJsonAsync($"/api/fulfilments/{fulfilmentId}/lines", new
            {
                orderLineId = lineId,
                qty = 2m,
            });
            fulfilmentLine.StatusCode.Should().Be(HttpStatusCode.OK);

            var picked = await client.PostAsync($"/api/fulfilments/{fulfilmentId}/picked", null);
            picked.StatusCode.Should().Be(HttpStatusCode.OK);
            var pickedBody = await picked.Content.ReadFromJsonAsync<JsonElement>();
            pickedBody.GetProperty("status").GetString().Should().Be("PICKED");

            var packed = await client.PostAsync($"/api/fulfilments/{fulfilmentId}/packed", null);
            packed.StatusCode.Should().Be(HttpStatusCode.OK);

            // Dispatch: the order line moves from allocated to fulfilled.
            var dispatched = await client.PostAsync($"/api/fulfilments/{fulfilmentId}/dispatch", null);
            dispatched.StatusCode.Should().Be(HttpStatusCode.OK);
            var dispatchedBody = await dispatched.Content.ReadFromJsonAsync<JsonElement>();
            dispatchedBody.GetProperty("status").GetString().Should().Be("DISPATCHED");
            dispatchedBody.GetProperty("shippedAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            var linesAfterDispatch = await client.GetAsync($"/api/orders/{orderId}/lines");
            var linesAfterDispatchBody = await linesAfterDispatch.Content.ReadFromJsonAsync<JsonElement>();
            linesAfterDispatchBody.GetProperty("items")[0].GetProperty("qtyFulfilled").GetDecimal().Should().Be(2m);

            // The order itself moves picked → packed → dispatched.
            var orderPicked = await client.PostAsync($"/api/orders/{orderId}/picked", null);
            orderPicked.StatusCode.Should().Be(HttpStatusCode.OK);
            var orderPacked = await client.PostAsync($"/api/orders/{orderId}/packed", null);
            orderPacked.StatusCode.Should().Be(HttpStatusCode.OK);
            var orderDispatched = await client.PostAsync($"/api/orders/{orderId}/dispatched", null);
            orderDispatched.StatusCode.Should().Be(HttpStatusCode.OK);

            // Delivery: created only for a DISPATCHED fulfilment.
            var deliveryResponse = await client.PostAsJsonAsync("/api/deliveries", new
            {
                fulfilmentId,
                courier = "Delhivery",
                trackingNumber = "TRK-" + suffix,
            });
            deliveryResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var delivery = await deliveryResponse.Content.ReadFromJsonAsync<JsonElement>();
            var deliveryId = delivery.GetProperty("id").GetGuid();
            delivery.GetProperty("status").GetString().Should().Be("CREATED");

            var inTransit = await client.PostAsync($"/api/deliveries/{deliveryId}/in-transit", null);
            inTransit.StatusCode.Should().Be(HttpStatusCode.OK);
            var inTransitBody = await inTransit.Content.ReadFromJsonAsync<JsonElement>();
            inTransitBody.GetProperty("status").GetString().Should().Be("IN_TRANSIT");

            var delivered = await client.PostAsJsonAsync($"/api/deliveries/{deliveryId}/delivered",
                new { recipientName = "Receiver", signatureRef = "sig-ref" });
            delivered.StatusCode.Should().Be(HttpStatusCode.OK);
            var deliveredBody = await delivered.Content.ReadFromJsonAsync<JsonElement>();
            deliveredBody.GetProperty("status").GetString().Should().Be("DELIVERED");
            deliveredBody.GetProperty("deliveredAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            // The delivery completing marks the fulfilment delivered.
            var fulfilmentAfter = await client.GetAsync($"/api/fulfilments/{fulfilmentId}");
            var fulfilmentAfterBody = await fulfilmentAfter.Content.ReadFromJsonAsync<JsonElement>();
            fulfilmentAfterBody.GetProperty("status").GetString().Should().Be("DELIVERED");

            // The order is marked delivered by the operator, then closed.
            var orderDelivered = await client.PostAsync($"/api/orders/{orderId}/delivered", null);
            orderDelivered.StatusCode.Should().Be(HttpStatusCode.OK);
            // Slice 9: invoice before close (orders.write implies billing.write).
            var invoice = await client.PostAsync($"/api/orders/{orderId}/invoice", null);
            invoice.StatusCode.Should().Be(HttpStatusCode.OK);
            var closed = await client.PostAsync($"/api/orders/{orderId}/close", null);
            closed.StatusCode.Should().Be(HttpStatusCode.OK);
            var closedBody = await closed.Content.ReadFromJsonAsync<JsonElement>();
            closedBody.GetProperty("status").GetString().Should().Be("CLOSED");

            // Closing a CLOSED order: 400.
            var closeAgain = await client.PostAsync($"/api/orders/{orderId}/close", null);
            closeAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The outbox carries one row per emitted event, each with its
            // real aggregate id.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ChannelCreated");
            outboxRows.Should().Contain(e => e.EventType == "B2bCustomerCreated");
            outboxRows.Should().Contain(e => e.EventType == "OrderCreditChecked");
            outboxRows.Should().Contain(e => e.EventType == "OrderConfirmed");
            outboxRows.Should().Contain(e => e.EventType == "OrderFulfilmentDispatched");
            outboxRows.Should().Contain(e => e.EventType == "OrderDelivered");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task IdempotencyReplay_ReturnsOriginalOrder_AndDuplicateNumber_Returns409()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "POS-" + suffix,
                name = "Retail",
            });
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            var first = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = (Guid?)null,
                customerId = (Guid?)null,
                storeId = (Guid?)null,
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var firstId = firstBody.GetProperty("id").GetGuid();

            // Same idempotency key, different order number: the original
            // order is returned (200, not 201, and the same id).
            var replay = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix + "-OTHER",
                channelId,
                b2bCustomerId = (Guid?)null,
                customerId = (Guid?)null,
                storeId = (Guid?)null,
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            replay.StatusCode.Should().Be(HttpStatusCode.OK);
            var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
            replayBody.GetProperty("id").GetGuid().Should().Be(firstId);
            replayBody.GetProperty("orderNumber").GetString().Should().Be("ORD-" + suffix);

            // Same order number, different idempotency key: 409.
            var duplicate = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = (Guid?)null,
                customerId = (Guid?)null,
                storeId = (Guid?)null,
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix + "-other",
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CancelConfirmedB2bOrder_ReleasesCredit_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "B2B-" + suffix,
                name = "Wholesale",
            });
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            var customerResponse = await client.PostAsJsonAsync("/api/b2b-customers", new
            {
                code = "CUST-" + suffix,
                legalName = "Acme Traders",
                gstin = (string?)null,
                creditLimit = 100000m,
                paymentTerms = (string?)null,
            });
            var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>();
            var customerId = customer.GetProperty("id").GetGuid();

            var orderResponse = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = customerId,
                customerId = (Guid?)null,
                storeId = Guid.NewGuid(),
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            var orderId = order.GetProperty("id").GetGuid();

            await client.PostAsJsonAsync($"/api/orders/{orderId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qtyOrdered = 2m,
                unitPrice = 100m, taxRatePercent = 18m, hsnCode = "0401",
            });
            await client.PostAsJsonAsync("/api/credit-checks", new
            {
                orderId,
                requestedAmount = (decimal?)null,
            });
            var confirmed = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirmed.StatusCode.Should().Be(HttpStatusCode.OK);

            var customerAfterConfirm = await client.GetAsync($"/api/b2b-customers/{customerId}");
            var customerAfterConfirmBody = await customerAfterConfirm.Content.ReadFromJsonAsync<JsonElement>();
            customerAfterConfirmBody.GetProperty("creditUsed").GetDecimal().Should().Be(200m);

            var cancelled = await client.PostAsync($"/api/orders/{orderId}/cancel", null);
            cancelled.StatusCode.Should().Be(HttpStatusCode.OK);
            var cancelledBody = await cancelled.Content.ReadFromJsonAsync<JsonElement>();
            cancelledBody.GetProperty("status").GetString().Should().Be("CANCELLED");

            var customerAfterCancel = await client.GetAsync($"/api/b2b-customers/{customerId}");
            var customerAfterCancelBody = await customerAfterCancel.Content.ReadFromJsonAsync<JsonElement>();
            customerAfterCancelBody.GetProperty("creditUsed").GetDecimal().Should().Be(0m);

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "OrderCancelled");
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DispatchFulfilment_OverFulfilment_Returns400_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "POS-" + suffix,
                name = "Retail",
            });
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            var orderResponse = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = (Guid?)null,
                customerId = (Guid?)null,
                storeId = Guid.NewGuid(),
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            var orderId = order.GetProperty("id").GetGuid();

            // One order line of 5.
            var line = await client.PostAsJsonAsync($"/api/orders/{orderId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qtyOrdered = 5m,
                unitPrice = 100m, taxRatePercent = 18m, hsnCode = "0401",
            });
            var lineBody = await line.Content.ReadFromJsonAsync<JsonElement>();
            var lineId = lineBody.GetProperty("id").GetGuid();

            await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            await client.PostAsync($"/api/orders/{orderId}/allocate", null);

            // First fulfilment of 3 dispatches.
            var fulfilment1Response = await client.PostAsJsonAsync("/api/fulfilments", new
            {
                orderId,
                warehouseId = (Guid?)null,
            });
            var fulfilment1 = await fulfilment1Response.Content.ReadFromJsonAsync<JsonElement>();
            var fulfilment1Id = fulfilment1.GetProperty("id").GetGuid();
            await client.PostAsJsonAsync($"/api/fulfilments/{fulfilment1Id}/lines", new
            {
                orderLineId = lineId,
                qty = 3m,
            });
            await client.PostAsync($"/api/fulfilments/{fulfilment1Id}/picked", null);
            await client.PostAsync($"/api/fulfilments/{fulfilment1Id}/packed", null);
            var dispatched1 = await client.PostAsync($"/api/fulfilments/{fulfilment1Id}/dispatch", null);
            dispatched1.StatusCode.Should().Be(HttpStatusCode.OK);

            // Second fulfilment of 3 would take the total to 6: 400.
            var fulfilment2Response = await client.PostAsJsonAsync("/api/fulfilments", new
            {
                orderId,
                warehouseId = (Guid?)null,
            });
            var fulfilment2 = await fulfilment2Response.Content.ReadFromJsonAsync<JsonElement>();
            var fulfilment2Id = fulfilment2.GetProperty("id").GetGuid();
            await client.PostAsJsonAsync($"/api/fulfilments/{fulfilment2Id}/lines", new
            {
                orderLineId = lineId,
                qty = 3m,
            });
            await client.PostAsync($"/api/fulfilments/{fulfilment2Id}/picked", null);
            await client.PostAsync($"/api/fulfilments/{fulfilment2Id}/packed", null);
            var dispatched2 = await client.PostAsync($"/api/fulfilments/{fulfilment2Id}/dispatch", null);
            dispatched2.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteGuards_Return409_WhenReferenced_And204_WhenUnused()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "B2B-" + suffix,
                name = "Wholesale",
            });
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            var customerResponse = await client.PostAsJsonAsync("/api/b2b-customers", new
            {
                code = "CUST-" + suffix,
                legalName = "Acme Traders",
                gstin = (string?)null,
                creditLimit = 100000m,
                paymentTerms = (string?)null,
            });
            var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>();
            var customerId = customer.GetProperty("id").GetGuid();

            await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = customerId,
                customerId = (Guid?)null,
                storeId = (Guid?)null,
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });

            // Both are referenced by the order: 409.
            var deleteChannel = await client.DeleteAsync($"/api/channels/{channelId}");
            deleteChannel.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var deleteCustomer = await client.DeleteAsync($"/api/b2b-customers/{customerId}");
            deleteCustomer.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // An unused channel deletes cleanly: 204.
            var spareChannelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "SPARE-" + suffix,
                name = "Spare",
            });
            var spareChannel = await spareChannelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var spareChannelId = spareChannel.GetProperty("id").GetGuid();
            var deleteSpare = await client.DeleteAsync($"/api/channels/{spareChannelId}");
            deleteSpare.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var getSpare = await client.GetAsync($"/api/channels/{spareChannelId}");
            getSpare.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task BlockedCustomer_HoldsOrder_AtConfirm_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var channelResponse = await client.PostAsJsonAsync("/api/channels", new
            {
                code = "B2B-" + suffix,
                name = "Wholesale",
            });
            var channel = await channelResponse.Content.ReadFromJsonAsync<JsonElement>();
            var channelId = channel.GetProperty("id").GetGuid();

            var customerResponse = await client.PostAsJsonAsync("/api/b2b-customers", new
            {
                code = "CUST-" + suffix,
                legalName = "Acme Traders",
                gstin = (string?)null,
                creditLimit = 100000m,
                paymentTerms = (string?)null,
            });
            var customer = await customerResponse.Content.ReadFromJsonAsync<JsonElement>();
            var customerId = customer.GetProperty("id").GetGuid();

            var orderResponse = await client.PostAsJsonAsync("/api/orders", new
            {
                orderNumber = "ORD-" + suffix,
                channelId,
                b2bCustomerId = customerId,
                customerId = (Guid?)null,
                storeId = Guid.NewGuid(),
                orderDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
            });
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            var orderId = order.GetProperty("id").GetGuid();

            await client.PostAsJsonAsync($"/api/orders/{orderId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qtyOrdered = 1m,
                unitPrice = 100m, taxRatePercent = 18m, hsnCode = "0401",
            });

            // The check approves while the customer is ACTIVE…
            var checkResponse = await client.PostAsJsonAsync("/api/credit-checks", new
            {
                orderId,
                requestedAmount = (decimal?)null,
            });
            var check = await checkResponse.Content.ReadFromJsonAsync<JsonElement>();
            check.GetProperty("result").GetString().Should().Be("APPROVED");

            // …then the customer is blocked, and the confirm is held.
            var blocked = await client.PostAsync($"/api/b2b-customers/{customerId}/block", null);
            blocked.StatusCode.Should().Be(HttpStatusCode.OK);
            var blockedBody = await blocked.Content.ReadFromJsonAsync<JsonElement>();
            blockedBody.GetProperty("status").GetString().Should().Be("BLOCKED");

            var confirm = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirm.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Unblock, and the same approved check lets it confirm.
            var unblocked = await client.PostAsync($"/api/b2b-customers/{customerId}/unblock", null);
            unblocked.StatusCode.Should().Be(HttpStatusCode.OK);
            var confirmed = await client.PostAsync($"/api/orders/{orderId}/confirm", null);
            confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await DeleteOrdersDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("orders.read", "orders.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Orders never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues. The sub claim is
    /// the fixed TestUserId so attribution is deterministic.
    /// </summary>
    private string CreateAccessToken(params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, TestUserId.ToString()),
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

    private static async Task DeleteOrdersDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("ORDERS_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // FK-safe order: children first, parents last.
            string[] tables =
            {
                "fulfilment_lines",
                "deliveries",
                "fulfilments",
                "credit_checks",
                "order_lines",
                "orders",
                "b2b_customers",
                "channels",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM orders.{table} WHERE tenant_id = @t", connection);
                    command.Parameters.AddWithValue("t", tenantId);
                    await command.ExecuteNonQueryAsync();
                }
                catch
                {
                    // Best effort: one table failing must not block the rest.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from here.
        }
    }

    private sealed class OrdersApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public OrdersApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("ORDERS_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Orders"] = connectionString;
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
                    ["ConnectionStrings:Orders"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_orders;Username=postgres;Password=<redacted>",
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

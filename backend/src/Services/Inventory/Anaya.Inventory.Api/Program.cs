using System.Text;
using Anaya.Inventory.Api;
using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Consumers;
using Anaya.Inventory.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Application (MediatR handlers, validators) + Infrastructure (DbContext,
// repositories, unit of work, outbox writer, inbox store).
// AddInventoryInfrastructure fails fast at startup if Jwt:SigningKey is
// missing or under 32 chars.
builder.Services.AddInventoryApplication();
builder.Services.AddInventoryInfrastructure(builder.Configuration);

// Tenancy: tenant_id claim from the JWT when authenticated, else the configured
// default tenant. The concrete type is registered so background workers can set
// the tenant override from the event they are handling (a worker scope has no
// HTTP request); ITenantProvider and IOverrideableTenantProvider both resolve
// from the same scoped instance.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<HttpContextTenantProvider>();
builder.Services.AddScoped<ITenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());
builder.Services.AddScoped<IOverrideableTenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());

// Cache: Redis when a connection string is configured, in-memory otherwise.
var redisConnection = builder.Configuration["Redis:ConnectionString"];
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

// JWT bearer auth: Inventory never mints tokens — it only validates Identity's,
// locally against the shared signing key. (Production note: move to RS256 +
// JWKS so services verify with a public key and Identity alone holds the
// private key.)
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:SigningKey"]!)),
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });

// Permission checks ("perm" claims in the token) + a fallback policy requiring
// an authenticated user for every controller. [AllowAnonymous] only on /health
// and /health/ready.
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build());

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "Anaya Inventory API",
        Version = "v1",
    });
    // Bearer support in Swagger UI (Slice A): paste the Identity JWT via
    // Authorize; it is sent as Authorization: Bearer on Try-it-out calls.
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization", Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer", BearerFormat = "JWT", In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Description = "Identity JWT (staff) or customer JWT on storefront routes.",
    });
    options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.Models.OpenApiSecurityScheme
        {
            Reference = new Microsoft.OpenApi.Models.OpenApiReference
            { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" },
        }] = Array.Empty<string>(),
    });
});

// Event consumers (resolved per message scope by the workers below).
builder.Services.AddScoped<ProcurementGoodsReceivedHandler>();
builder.Services.AddScoped<ProductionReceiptPostedHandler>();
builder.Services.AddScoped<ProductionRawMaterialIssuedHandler>();
// Inventory integration pass L1–L5 (2026-12-19): POS sale/void post stock
// directly (no reservation), order confirm reserves, cancel releases,
// dispatch consumes (partially on a split fulfilment).
builder.Services.AddScoped<PosSaleCompletedHandler>();
builder.Services.AddScoped<PosSaleVoidedHandler>();
builder.Services.AddScoped<OrderConfirmedHandler>();
builder.Services.AddScoped<OrderCancelledHandler>();
builder.Services.AddScoped<OrderFulfilmentDispatchedHandler>();
// Inventory integration pass L6–L10 (2026-12-19): returns receipt posts in
// then quarantines, restock/dispose/exchange/refund disposition the
// quarantined goods (mixed restock+dispose in one event), exchange also
// posts the replacement out.
builder.Services.AddScoped<ReturnReceivedHandler>();
builder.Services.AddScoped<ReturnRestockedHandler>();
builder.Services.AddScoped<ReturnDisposedHandler>();
builder.Services.AddScoped<ReturnCancelledHandler>();
builder.Services.AddScoped<ReturnExchangedHandler>();
builder.Services.AddScoped<ReturnRefundedHandler>();
// Inventory integration pass L11–L13 (2026-12-19): a completed supplier
// return posts out of the GRN's store; a warehouse transfer posts out of
// the source store at dispatch and into the destination at receipt (short
// receipt leaves the difference in neither store).
builder.Services.AddScoped<ProcurementSupplierReturnCompletedHandler>();
builder.Services.AddScoped<WarehouseStockTransferDispatchedHandler>();
builder.Services.AddScoped<WarehouseStockTransferReceivedHandler>();

// Slice 7 handheld downstream consumer (offline documents).
builder.Services.AddScoped<PosOfflineDocumentIngestedHandler>();
// Slice 9 (S-E7.4/S-E7.5): RTO + refused/damaged goods post IN + quarantine.
builder.Services.AddScoped<OrderDeliveryRtoReceivedHandler>();
builder.Services.AddScoped<OrderDeliveryPartiallyDeliveredHandler>();
builder.Services.AddScoped<InventoryImportApplyHandler>();
builder.Services.AddHostedService<ImportApplyConsumerWorker>();
builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHostedService<ReservationExpiryWorker>();
builder.Services.AddHostedService<PosOfflineDocumentIngestedConsumerWorker>();
builder.Services.AddHostedService<ProcurementGoodsReceivedConsumerWorker>();
builder.Services.AddHostedService<ProductionReceiptPostedConsumerWorker>();
builder.Services.AddHostedService<ProductionRawMaterialIssuedConsumerWorker>();
builder.Services.AddHostedService<PosSaleCompletedConsumerWorker>();
builder.Services.AddHostedService<PosSaleVoidedConsumerWorker>();
builder.Services.AddHostedService<OrderConfirmedConsumerWorker>();
builder.Services.AddHostedService<OrderCancelledConsumerWorker>();
builder.Services.AddHostedService<OrderFulfilmentDispatchedConsumerWorker>();
builder.Services.AddHostedService<ReturnReceivedConsumerWorker>();
builder.Services.AddHostedService<ReturnRestockedConsumerWorker>();
builder.Services.AddHostedService<ReturnDisposedConsumerWorker>();
builder.Services.AddHostedService<ReturnCancelledConsumerWorker>();
builder.Services.AddHostedService<ReturnExchangedConsumerWorker>();
builder.Services.AddHostedService<ReturnRefundedConsumerWorker>();
builder.Services.AddHostedService<ProcurementSupplierReturnCompletedConsumerWorker>();
builder.Services.AddHostedService<WarehouseStockTransferDispatchedConsumerWorker>();
builder.Services.AddHostedService<WarehouseStockTransferReceivedConsumerWorker>();
builder.Services.AddHostedService<OrderDeliveryRtoReceivedConsumerWorker>();
builder.Services.AddHostedService<OrderDeliveryPartiallyDeliveredConsumerWorker>();
// All consumers are wired: each event carries its store (GRN and POS events
// carry StoreId; Production events carry the work order's store — store_id
// on work_orders, added 2026-12-04; OrderConfirmed carries the fulfilling
// store, enforced at confirm; Returns events carry the receiving store,
// required at receipt since 2026-12-19; the supplier-return event carries
// the GRN's store, copied at create; transfer events carry both stores and
// their lines), or the store is recovered from the reservation row
// (OrderCancelled / OrderFulfilmentDispatched), so the store never comes
// from a guess or the ambient tenant provider.
builder.Services.AddHealthChecks().AddDbContextCheck<InventoryDbContext>("inventory-db");

var app = builder.Build();

// Global exception handler: any unhandled exception becomes a 500 ProblemDetails.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    await Results.Problem(
        title: "An internal error occurred.",
        statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context);
}));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Liveness: always 200 while the process is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// Readiness: 200 only when the inventory database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

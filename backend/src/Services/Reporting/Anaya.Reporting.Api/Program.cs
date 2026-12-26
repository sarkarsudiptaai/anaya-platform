using System.Text;
using Anaya.Reporting.Api;
using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Consumers;
using Anaya.Reporting.Infrastructure;
using Anaya.Reporting.Infrastructure.Consumers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Application (MediatR handlers, validators, consumers) + Infrastructure
// (Mongo collections, repositories, outbox writer, inbox store).
// AddReportingInfrastructure fails fast at startup if Jwt:SigningKey is
// missing or under 32 chars.
builder.Services.AddReportingApplication();
builder.Services.AddReportingInfrastructure(builder.Configuration);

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

// JWT bearer auth: Reporting never mints tokens — it only validates Identity's,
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
        Title = "Anaya Reporting API",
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

// Consumer workers (REPORTING_DESIGN_SPEC.md §3): one worker per event,
// queue reporting.<EventName>, routing key = event name. The handlers are
// registered here, the Inventory precedent — a worker resolves its handler
// from its own scope, after setting the tenant override from the event.
// The tenant-override registration above stays in place for these (§7).
builder.Services.AddScoped<PosSaleCompletedHandler>();
builder.Services.AddScoped<PosSaleVoidedHandler>();
builder.Services.AddScoped<PosDaySessionClosedHandler>();
builder.Services.AddScoped<InventoryStockReceivedHandler>();
builder.Services.AddScoped<InventoryStockAdjustedHandler>();
builder.Services.AddScoped<ReturnsHandler>();
builder.Services.AddScoped<LoyaltyPointsHandler>();
builder.Services.AddScoped<ForecastEvaluatedHandler>();
builder.Services.AddScoped<OrdersHandler>();
builder.Services.AddScoped<JournalEntryPostedHandler>();
builder.Services.AddScoped<GoodsReceivedHandler>();
builder.Services.AddScoped<InvoiceMatchHandler>();
builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHostedService<PosSaleCompletedConsumerWorker>();
builder.Services.AddHostedService<PosSaleVoidedConsumerWorker>();
builder.Services.AddHostedService<PosDaySessionClosedConsumerWorker>();
builder.Services.AddHostedService<InventoryStockReceivedConsumerWorker>();
builder.Services.AddHostedService<InventoryStockAdjustedConsumerWorker>();
builder.Services.AddHostedService<ReturnReceivedConsumerWorker>();
builder.Services.AddHostedService<ReturnRefundedConsumerWorker>();
builder.Services.AddHostedService<LoyaltyPointsEarnedConsumerWorker>();
builder.Services.AddHostedService<LoyaltyPointsRedeemedConsumerWorker>();
builder.Services.AddHostedService<LoyaltyPointsAdjustedConsumerWorker>();
builder.Services.AddHostedService<ForecastEvaluatedConsumerWorker>();
builder.Services.AddHostedService<OrderConfirmedConsumerWorker>();
builder.Services.AddHostedService<OrderFulfilmentDispatchedConsumerWorker>();
builder.Services.AddHostedService<OrderDeliveredConsumerWorker>();
builder.Services.AddHostedService<JournalEntryPostedConsumerWorker>();
builder.Services.AddHostedService<ProcurementGoodsReceivedConsumerWorker>();
builder.Services.AddHostedService<ProcurementInvoiceMatchedConsumerWorker>();
builder.Services.AddHostedService<ProcurementInvoiceMismatchConsumerWorker>();
builder.Services.AddHealthChecks().AddCheck<MongoHealthCheck>("reporting-db");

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

// Readiness: 200 only when MongoDB answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

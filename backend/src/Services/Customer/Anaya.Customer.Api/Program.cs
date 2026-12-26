using System.Text;
using Anaya.Customer.Api;
using Anaya.Customer.Application;
using Anaya.Customer.Application.Consumers;
using Anaya.Customer.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Application (MediatR handlers, validators) + Infrastructure (DbContext,
// repositories, unit of work, outbox writer, inbox store).
// AddCustomerInfrastructure fails fast at startup if Jwt:SigningKey is
// missing or under 32 chars.
builder.Services.AddCustomerApplication();
builder.Services.AddCustomerInfrastructure(builder.Configuration);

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

// JWT bearer auth: Customer never mints tokens — it only validates Identity's,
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
        Title = "Anaya Customer API",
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

// Slice 10 Part A consumers: earn on PosSaleCompleted, clawback/reversal
// on PosSaleVoided, proportional clawback on ReturnRefunded — inbox-
// idempotent, tenant override from the event. Plus the scheduled points-
// expiry sweep, which also emits the loyalty liability feed for Finance.
builder.Services.AddScoped<PosSaleCompletedHandler>();
builder.Services.AddScoped<PosSaleVoidedHandler>();
builder.Services.AddScoped<ReturnRefundedHandler>();
builder.Services.AddScoped<OrderCancelledLoyaltyHandler>();
builder.Services.AddScoped<CustomerImportApplyHandler>();
builder.Services.AddHostedService<ImportApplyConsumerWorker>();
builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHostedService<PosSaleCompletedConsumerWorker>();
builder.Services.AddHostedService<PosSaleCustomerAttachedConsumerWorker>();
builder.Services.AddHostedService<PosSaleVoidedConsumerWorker>();
builder.Services.AddHostedService<ReturnRefundedConsumerWorker>();
builder.Services.AddHostedService<OrderCancelledLoyaltyConsumerWorker>();
builder.Services.AddHostedService<PointsExpiryWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<CustomerDbContext>("customer-db");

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

// Readiness: 200 only when the Customer database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

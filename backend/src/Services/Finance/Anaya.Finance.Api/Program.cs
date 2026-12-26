using System.Text;
using Anaya.Finance.Api;
using Anaya.Finance.Application;
using Anaya.Finance.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Application (MediatR handlers, validators) + Infrastructure (DbContext,
// repositories, unit of work, outbox writer, inbox store).
// AddFinanceInfrastructure fails fast at startup if Jwt:SigningKey is
// missing or under 32 chars.
builder.Services.AddFinanceApplication();
builder.Services.AddFinanceInfrastructure(builder.Configuration);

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

// JWT bearer auth: Finance never mints tokens — it only validates Identity's,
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
        Title = "Anaya Finance API",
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

// Slice 12: Finance consumes the money cycles (POS sale/void, order
// invoice, GRN, supplier invoice, refund, day close, COD/courier, udhaar,
// loyalty liability, COGS) into the simple traditional books. D-4 freeze
// (Babi, 2026-12-20): built-in GL is the book of record, kept simple and
// traditional — not accounting software. Failed postings case in the
// visible queue instead of nacking forever.
builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHostedService<FinancePosSaleCompletedWorker>();
builder.Services.AddHostedService<FinancePosSaleVoidedWorker>();
builder.Services.AddHostedService<FinanceOrderInvoiceIssuedWorker>();
builder.Services.AddHostedService<FinanceProcurementGoodsReceivedWorker>();
builder.Services.AddHostedService<FinanceProcurementInvoiceApprovedWorker>();
builder.Services.AddHostedService<FinanceReturnRefundedWorker>();
builder.Services.AddHostedService<FinancePosDaySessionClosedWorker>();
builder.Services.AddHostedService<FinanceOrderCodCollectedWorker>();
builder.Services.AddHostedService<FinanceCourierSettlementApprovedWorker>();
builder.Services.AddHostedService<FinanceCustomerCreditDebitedWorker>();
builder.Services.AddHostedService<FinanceCustomerCreditRepaidWorker>();
builder.Services.AddHostedService<FinanceLoyaltyLiabilityReportedWorker>();
builder.Services.AddHostedService<FinanceInventoryCogsPostedWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<FinanceDbContext>("finance-db");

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

// Readiness: 200 only when the Finance database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

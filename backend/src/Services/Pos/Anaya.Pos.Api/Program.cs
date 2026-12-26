using System.Text;
using Anaya.Pos.Api;
using Anaya.Pos.Application;
using Anaya.Pos.Application.Consumers;
using Anaya.Pos.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Application (MediatR handlers, validators) + Infrastructure (DbContext,
// repositories, unit of work, outbox writer, inbox store).
// AddPosInfrastructure fails fast at startup if Jwt:SigningKey is
// missing or under 32 chars.
builder.Services.AddPosApplication();
builder.Services.AddPosInfrastructure(builder.Configuration);

// Tenancy: tenant_id claim from the JWT when authenticated, else the configured
// default tenant. The concrete type is registered so background workers can set
// the tenant override from the event they are handling (a worker scope has no
// HTTP request); ITenantProvider and IOverrideableTenantProvider both resolve
// from the same scoped instance.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<HttpContextTenantProvider>();
builder.Services.AddScoped<ITenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());
builder.Services.AddScoped<IOverrideableTenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());

// Actor from JWT claims (Slice 3): stamps CreatedBy/UpdatedBy and feeds the
// command actor; approver step-up tokens validate against the same JWT config.
builder.Services.AddScoped<HttpContextActorProvider>();
builder.Services.AddScoped<IActorProvider>(sp => sp.GetRequiredService<HttpContextActorProvider>());
builder.Services.AddSingleton<ApproverTokenValidator>();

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

// JWT bearer auth: POS never mints tokens — it only validates Identity's,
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
        Title = "Anaya POS API",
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

// One event consumer (built 2026-12-19, S-E1.8): ReturnReceived marks the
// original sale RETURNED and accumulates returned quantity per line —
// queue pos.return-received, routing key = event name, tenant override
// from the event, ack on success, nack/requeue on failure (an over-return
// or a return against a voided/unknown sale stays visible, never silently
// acked; DLQ is S-E12.1). Everything else POS only publishes: a completed
// sale emits PosSaleCompleted (with its lines, so Inventory can post the
// stock out without a follow-up read) and a void emits PosSaleVoided; day
// sessions, sync completions and conflicts emit their own events
// (PosDaySessionOpened, PosDaySessionClosed, PosSaleCompleted,
// PosSaleVoided, PosOfflineSyncCompleted, PosSyncConflictRaised).
builder.Services.AddScoped<ReturnReceivedHandler>();
// Slice 4 (S-E3.5): master propagation into the POS pack.
builder.Services.AddScoped<MasterPropagationHandler>();
builder.Services.AddHostedService<MasterPropagationConsumerWorker>();
builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHostedService<ReturnReceivedConsumerWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<PosDbContext>("pos-db");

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

// Readiness: 200 only when the POS database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

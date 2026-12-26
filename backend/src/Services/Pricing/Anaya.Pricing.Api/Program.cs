using System.Text;
using Anaya.Pricing.Api;
using Anaya.Pricing.Application;
using Anaya.Pricing.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Database: the schema is managed by sql/03_pricing.sql, not by EF migrations.
builder.Services.AddDbContext<PricingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Pricing")));

// Tenancy: tenant_id claim from the JWT, falling back to the configured
// default tenant. Registered scoped — one instance per request, so the
// tenant can never leak across requests.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<HttpContextTenantProvider>();
builder.Services.AddScoped<ITenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());
builder.Services.AddScoped<IOverrideableTenantProvider>(sp => sp.GetRequiredService<HttpContextTenantProvider>());

// Application layer: MediatR handlers + FluentValidation pipeline.
builder.Services.AddPricingApplication();

// Infrastructure layer: repositories, UnitOfWork (the DbContext), outbox/inbox.
builder.Services.AddPricingInfrastructure();

// Auth: validate Identity-minted JWTs locally against the shared signing
// key (HS256 in dev; production note in Identity: move to RS256 + JWKS).
// Authorization is permission-based: Shared.Security checks the "perm"
// claims; Pricing never checks role names. The fallback policy requires an
// authenticated user on every controller; only /health and /health/ready
// are anonymous.
var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be set (at least 32 characters). Use a secret store or " +
        "an environment variable in real environments; appsettings.Development.json " +
        "holds a dev-only placeholder.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "anaya-identity",
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "anaya-services",
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// Event consumer: first consumer of CatalogSkuCreated.
builder.Services.AddScoped<CatalogSkuCreatedHandler>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "Anaya Pricing API",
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

builder.Services.AddHostedService<PricingOutboxRelayWorker>();
builder.Services.AddHostedService<CatalogSkuCreatedConsumerWorker>();
builder.Services.AddScoped<Anaya.Pricing.Application.Consumers.PricingImportApplyHandler>();
builder.Services.AddHostedService<ImportApplyConsumerWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<PricingDbContext>("pricing-db");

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

app.UseAuthentication();
app.UseAuthorization();

// Liveness: always 200 while the process is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// Readiness: 200 only when the pricing database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

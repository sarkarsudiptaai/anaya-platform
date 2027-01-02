using System.Text;
using Anaya.Identity.Api;
using Anaya.Identity.Application;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Infrastructure;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Database: the schema is managed by sql/01_identity.sql + sql/01b_identity_auth.sql,
// not by EF migrations.
builder.Services.AddDbContext<IdentityDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Identity")));

// Application depends on the IIdentityDbContext / IUnitOfWork abstractions; resolve
// them from the registered DbContext so all three share one instance per scope.
builder.Services.AddScoped<IIdentityDbContext>(sp =>
    sp.GetRequiredService<IdentityDbContext>());
builder.Services.AddScoped<IUnitOfWork>(sp =>
    sp.GetRequiredService<IdentityDbContext>());

// Tenancy: tenant_id claim from the JWT when authenticated, else the configured
// default tenant.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, HttpContextTenantProvider>();

// Application (MediatR handlers, validators) + Infrastructure (repositories,
// token services, outbox writer). AddIdentityInfrastructure fails fast
// at startup if Jwt:SigningKey is missing or under 32 chars.
builder.Services.AddIdentityApplication();
builder.Services.AddIdentityInfrastructure(builder.Configuration);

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

// JWT bearer auth: this service mints the tokens, every service validates them
// locally against the shared signing key. (Production note: move to RS256 + JWKS
// so services verify with a public key and Identity alone holds the private key.)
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
// an authenticated user for every controller. [AllowAnonymous] only on /health,
// /health/ready, AuthController, and TenantsController.Create.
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
        Title = "Anaya Identity API",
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

builder.Services.AddHostedService<OutboxRelayWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<IdentityDbContext>("identity-db");

var app = builder.Build();
app.UseCorrelationId();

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

// Readiness: 200 only when the identity database answers.
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Fail fast at startup if Jwt:SigningKey is missing or under 32 chars —
// the same rule every service's Infrastructure enforces. The gateway never
// mints tokens; it only validates Identity's, locally against the shared
// signing key. (Production note: move to RS256 + JWKS so services verify
// with a public key and Identity alone holds the private key.)
var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be set (at least 32 characters). Use a secret store or " +
        "environment variable in real environments; appsettings.Development.json " +
        "carries a DEV ONLY placeholder.");
}

// JWT bearer auth: Issuer "anaya-identity", Audience "anaya-services".
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });

// One policy: any authenticated user. Per-route AuthorizationPolicy in
// appsettings.json ("AuthenticatedUser") applies it to every proxied route
// except the two anonymous Identity routes (login/refresh and tenant
// registration — there is no token yet, so they must stay public).
// Deliberately NO fallback policy: a fallback would challenge the anonymous
// routes too, and YARP routes without an AuthorizationPolicy carry no
// authorization metadata for the fallback to skip.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AuthenticatedUser", policy => policy.RequireAuthenticatedUser());

// YARP reverse proxy: routes + clusters come from appsettings.json
// ("ReverseProxy" section), so adding a service is a config change, not code.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// G8 (Slice A): rate limiting on anonymous routes. Fixed window per
// client IP; policies are named from appsettings ReverseProxy routes
// (RateLimiterPolicy). Limits are config-overridable (RateLimit:*).
// Auth (OTP/login/register) is stricter than public storefront reads.
var storefrontPermit = builder.Configuration.GetValue("RateLimit:StorefrontPermitPerMinute", 120);
var authPermit = builder.Configuration.GetValue("RateLimit:AuthPermitPerMinute", 30);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("storefront", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = storefrontPermit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

// Aggregated Swagger (Slice A): the gateway itself has no controllers;
// its UI lists every service's OpenAPI document, fetched through the
// /<service>/swagger proxy routes (downstream UseSwagger is
// Development-gated, so this only resolves in Development).
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "Anaya Gateway API",
        Version = "v1",
        Description = "Aggregated view: pick a service from the definition dropdown. " +
            "Try-it-out with a bearer token is best on the direct service /swagger " +
            "(see /swagger-links), because document paths are service-relative.",
    });
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization", Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer", BearerFormat = "JWT",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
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

builder.Services.AddHealthChecks();

var app = builder.Build();

// Global exception handler: any unhandled exception becomes a 500 ProblemDetails.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    await Results.Problem(
        title: "An internal error occurred.",
        statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context);
}));

// Liveness: always 200 while the process is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// Readiness: 200 while the gateway itself is up. It checks NOTHING
// downstream — a downstream service being down does not make the gateway
// unhealthy; each proxied call fails on its own (502) instead.
app.MapGet("/health/ready", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

if (app.Environment.IsDevelopment())
{
    // Aggregated Swagger UI at /swagger (Development only, same gate as
    // every service). One definition per service via the proxy routes.
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Gateway");
        foreach (var (prefix, name, _) in SwaggerServices.All)
            options.SwaggerEndpoint($"/{prefix}/swagger/v1/swagger.json", name);
    });
    // Direct links page: Try-it-out works fully on each service's own
    // /swagger (paths + bearer). Host is config-overridable for docker.
    app.MapGet("/swagger-links", (IConfiguration config) =>
    {
        var host = config["Swagger:ServiceHost"] ?? "localhost";
        var rows = string.Join("", SwaggerServices.All.Select(s =>
            $"<li><a href=\"http://{host}:{s.Port}/swagger\">{s.Name}</a> " +
            $"(http://{host}:{s.Port}/swagger)</li>"));
        return Results.Content(
            "<h1>Anaya Swagger (Development)</h1><ul>" + rows + "</ul>" +
            "<p>Aggregated view: <a href=\"/swagger\">/swagger</a>. " +
            "Authorize with the Identity JWT on each service UI.</p>",
            "text/html");
    }).AllowAnonymous();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// The proxy. Authorization is enforced per route by the AuthorizationPolicy
// in appsettings.json before anything is forwarded; the Authorization
// header is forwarded downstream unchanged (YARP default — it copies all
// headers except hop-by-hop ones), so each service still sees the caller's
// token and enforces its own permission policies.
app.MapReverseProxy();

app.Run();

/// <summary>Service catalogue for aggregated Swagger (prefix = gateway
/// route prefix, port = direct localhost port).</summary>
public static class SwaggerServices
{
    public static readonly (string Prefix, string Name, int Port)[] All =
    {
        ("identity", "Identity", 5001), ("catalog", "Catalog", 5002),
        ("pricing", "Pricing", 5003), ("procurement", "Procurement", 5004),
        ("production", "Production", 5005), ("inventory", "Inventory", 5006),
        ("warehouse", "Warehouse", 5007), ("pos", "POS", 5008),
        ("orders", "Orders", 5009), ("returns", "Returns", 5010),
        ("customer", "Customer", 5011), ("finance", "Finance", 5012),
        ("gst", "GST", 5013), ("planning", "Planning", 5014),
        ("exceptions", "Exceptions", 5015), ("reporting", "Reporting", 5016),
        ("integration", "Integration", 5017),
    };
}

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

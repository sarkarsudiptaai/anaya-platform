using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using System.Diagnostics;
using System.Net.Sockets;
using Anaya.Shared.Security;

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
        Description = "One Gateway route: pick a service from the definition dropdown. " +
            "Authorize once with the Identity JWT; Try-it-out calls go through " +
            "this Gateway prefix (servers are rewritten per service).",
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
app.UseCorrelationId();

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

// Aggregated health (2027-01-02 observability slice): TCP reachability of
// Postgres/Redis/RabbitMQ/Mongo + HTTP /health of every downstream service
// (via ReverseProxy cluster addresses). Honest per-check status — a check
// that cannot run says NOT_CONFIGURED, a failed probe says DOWN with the
// error; nothing is reported ok without a real probe. Anonymous callers
// get only the overall status; authenticated callers get the detail.
// Config: Health:PostgresHost/Port, Health:RedisHost/Port,
// Health:RabbitHost/Port, Health:MongoHost/Port, Health:TimeoutMs
// (env: Health__PostgresHost etc.). Defaults are localhost standard ports.
app.MapGet("/health/aggregate", async (HttpContext http, IConfiguration config, CancellationToken ct) =>
{
    var timeoutMs = config.GetValue("Health:TimeoutMs", 2000);
    async Task<object> Tcp(string name, string hostKey, int defaultPort)
    {
        var host = config[$"Health:{hostKey}Host"];
        var port = config.GetValue($"Health:{hostKey}Port", defaultPort);
        if (string.IsNullOrWhiteSpace(host)) host = "localhost";
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            await client.ConnectAsync(host, port, cts.Token);
            return new { name, status = "UP", latencyMs = sw.ElapsedMilliseconds, detail = $"{host}:{port}" };
        }
        catch (Exception ex)
        {
            return new { name, status = "DOWN", latencyMs = sw.ElapsedMilliseconds, detail = $"{host}:{port} {ex.GetType().Name}" };
        }
    }
    var checks = new List<object>
    {
        await Tcp("postgres", "Postgres", 5432),
        await Tcp("redis", "Redis", 6379),
        await Tcp("rabbitmq", "Rabbit", 5672),
        await Tcp("mongodb", "Mongo", 27017),
    };
    using var httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
    foreach (var (prefix, name, _) in SwaggerServices.All)
    {
        var address = config.GetSection($"ReverseProxy:Clusters:{prefix}:Destinations")
            .GetChildren().Select(d => d["Address"]).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        if (address is null)
        {
            checks.Add(new { name = $"service:{prefix}", status = "NOT_CONFIGURED", latencyMs = 0L, detail = "no cluster destination" });
            continue;
        }
        var sw = Stopwatch.StartNew();
        try
        {
            using var resp = await httpClient.GetAsync($"{address.TrimEnd('/')}/health", ct);
            checks.Add(new { name = $"service:{prefix}", status = resp.IsSuccessStatusCode ? "UP" : "DOWN",
                latencyMs = sw.ElapsedMilliseconds, detail = $"HTTP {(int)resp.StatusCode}" });
        }
        catch (Exception ex)
        {
            checks.Add(new { name = $"service:{prefix}", status = "DOWN",
                latencyMs = sw.ElapsedMilliseconds, detail = ex.GetType().Name });
        }
    }
    var statuses = checks.Select(c => (string)c.GetType().GetProperty("status")!.GetValue(c)!).ToList();
    var overall = statuses.All(x => x == "UP") ? "UP"
        : statuses.Any(x => x == "UP") ? "DEGRADED" : "DOWN";
    var correlationId = http.Items[CorrelationIdMiddleware.ItemKey]?.ToString();
    if (http.User.Identity?.IsAuthenticated != true)
        return Results.Ok(new { status = overall, correlationId });
    return Results.Ok(new { status = overall, correlationId, checks });
}).AllowAnonymous();

if (app.Environment.IsDevelopment())
{
    // Aggregated Swagger UI at /swagger (Development only, same gate as
    // every service). One definition per service via the proxy routes.
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Gateway");
        foreach (var (prefix, name, _) in SwaggerServices.All)
            options.SwaggerEndpoint($"/swagger-docs/{prefix}/v1/swagger.json", name);
        options.EnablePersistAuthorization();
    });
    // Single-route OpenAPI: fetch each service document through its
    // cluster and rewrite servers to the Gateway prefix, so Try-it-out
    // from the one /swagger UI calls /<prefix>/api/... (authenticated
    // YARP route) instead of service-relative /api/... on the Gateway.
    // The plain /<prefix>/swagger/v1/swagger.json YARP routes remain.
    app.MapGet("/swagger-docs/{prefix}/v1/swagger.json",
        async (string prefix, IConfiguration config, CancellationToken ct) =>
    {
        var svc = SwaggerServices.All.FirstOrDefault(x => x.Prefix == prefix);
        if (svc.Prefix is null) return Results.NotFound();
        var address = config.GetSection($"ReverseProxy:Clusters:{prefix}:Destinations")
            .GetChildren().Select(d => d["Address"]).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        if (address is null) return Results.Problem("No cluster destination configured.", statusCode: 502);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var json = await http.GetStringAsync(
                $"{address.TrimEnd('/')}/swagger/v1/swagger.json", ct);
            var doc = JsonNode.Parse(json)!.AsObject();
            doc["servers"] = new JsonArray(new JsonObject
            {
                ["url"] = $"/{prefix}",
                ["description"] = "Via Anaya Gateway",
            });
            return Results.Content(doc.ToJsonString(), "application/json");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Results.Problem(
                $"{svc.Name} ({svc.Port}) unreachable — start all APIs in VS, then refresh.",
                statusCode: 502);
        }
    }).AllowAnonymous();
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

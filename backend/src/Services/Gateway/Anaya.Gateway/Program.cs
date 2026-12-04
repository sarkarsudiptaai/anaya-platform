using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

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

app.UseAuthentication();
app.UseAuthorization();

// The proxy. Authorization is enforced per route by the AuthorizationPolicy
// in appsettings.json before anything is forwarded; the Authorization
// header is forwarded downstream unchanged (YARP default — it copies all
// headers except hop-by-hop ones), so each service still sees the caller's
// token and enforces its own permission policies.
app.MapReverseProxy();

app.Run();

// Required so WebApplicationFactory can use this entry point in tests.
public partial class Program
{
}

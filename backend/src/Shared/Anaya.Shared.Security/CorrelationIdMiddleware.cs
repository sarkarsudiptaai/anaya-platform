using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Anaya.Shared.Security;

/// <summary>
/// Correlation-id middleware (2027-01-02 observability slice). Accepts an
/// inbound X-Correlation-Id (bounded length/charset, else replaced),
/// generates one when absent, echoes it on the response, stores it in
/// HttpContext.Items["CorrelationId"] and opens a log scope so every log
/// line for the request carries it. Gateway forwards the header downstream
/// (YARP default), so one id traces a request across services once each
/// service calls UseCorrelationId() — wired in Gateway + Identity; other
/// services adopt with the same one line (docs/OBSERVABILITY.md).
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = IsValid(incoming) ? incoming : Guid.NewGuid().ToString("N");
        context.Items[ItemKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        using (logger.BeginScope(new Dictionary<string, object> { [ItemKey] = correlationId }))
        {
            await next(context);
        }
    }

    private static bool IsValid(string value) =>
        value.Length is >= 8 and <= 128 &&
        value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');
}

public static class CorrelationIdExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>();
}

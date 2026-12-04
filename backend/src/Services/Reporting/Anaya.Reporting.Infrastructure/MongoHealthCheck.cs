using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// Readiness probe for MongoDB: pings the reporting database
/// (<c>anaya_reporting</c>). Healthy only when Mongo answers. The database
/// name comes from the connection string, falling back to the design-spec
/// name when the string carries none.
/// </summary>
public sealed class MongoHealthCheck : IHealthCheck
{
    private readonly IMongoClient _client;
    private readonly string _databaseName;

    public MongoHealthCheck(IMongoClient client, IConfiguration config)
    {
        _client = client;
        var connectionString = config.GetConnectionString("Reporting") ?? "";
        _databaseName = MongoUrl.Create(connectionString).DatabaseName ?? "anaya_reporting";
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await _client.GetDatabase(_databaseName)
                .RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct);
            return HealthCheckResult.Healthy("MongoDB is reachable.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("MongoDB is unreachable.", ex);
        }
    }
}

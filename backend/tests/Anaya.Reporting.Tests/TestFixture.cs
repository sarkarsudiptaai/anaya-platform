using MongoDB.Bson;
using MongoDB.Driver;

namespace Anaya.Reporting.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so
/// documents created by one run never collide with another. Dispose deletes
/// every document created under that tenant (best effort), so repeated runs
/// stay clean. Requires REPORTING_TEST_CONNECTION to be set (a MongoDB
/// connection string, e.g. mongodb://localhost:27017); see tests/README.md.
///
/// Reporting stores documents in MongoDB, not rows in PostgreSQL, so there
/// are no foreign keys to order by — cleanup deletes by tenantId from every
/// collection. Definitions are seeded per tenant (52 KPI + 24 report
/// definitions), so cleanup also removes the seeded definitions for the
/// fixture tenant. The outbox/inbox collections are cleaned last, after the
/// documents whose writes produced them.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public const string DatabaseName = "anaya_reporting";

    public string ConnectionString => Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public IMongoDatabase CreateDatabase()
    {
        var client = new MongoClient(ConnectionString);
        return client.GetDatabase(DatabaseName);
    }

    public IMongoCollection<BsonDocument> Collection(string name) =>
        CreateDatabase().GetCollection<BsonDocument>(name);

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            var database = CreateDatabase();

            // No FKs in Mongo: any order works; definitions and outbox/inbox
            // are last only for readability.
            string[] collections =
            {
                "kpi_values",
                "report_snapshots",
                "dashlets",
                "dashboards",
                "kpi_definitions",
                "report_definitions",
                "outbox_events",
                "inbox_events",
            };

            foreach (var name in collections)
            {
                try
                {
                    var collection = database.GetCollection<BsonDocument>(name);
                    // Element names follow the driver's default convention
                    // (property names as-is: "TenantId", not "tenantId"),
                    // and Guids are stored as BSON binary — filter on the
                    // Guid value, not its string form.
                    collection.DeleteMany(
                        Builders<BsonDocument>.Filter.Eq("TenantId", TenantId));
                }
                catch
                {
                    // Best effort: one collection failing must not block the rest.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from Dispose.
        }
    }
}

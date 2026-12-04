using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// Marks a test as requiring a live MongoDB database. The test is skipped
/// (not failed) when REPORTING_TEST_CONNECTION is not set. See tests/README.md.
/// This is the Mongo equivalent of the other services' RequiresPostgresAttribute
/// (Reporting has no PostgreSQL database — framework CONVENTIONS.md).
/// </summary>
public sealed class RequiresMongoAttribute : FactAttribute
{
    public RequiresMongoAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION")))
        {
            Skip = "Set REPORTING_TEST_CONNECTION to run database tests.";
        }
    }
}

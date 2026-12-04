using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// Marks a test as requiring a live PostgreSQL database. The test is skipped
/// (not failed) when PRODUCTION_TEST_CONNECTION is not set. See tests/README.md.
/// </summary>
public sealed class RequiresPostgresAttribute : FactAttribute
{
    public RequiresPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PRODUCTION_TEST_CONNECTION")))
        {
            Skip = "Set PRODUCTION_TEST_CONNECTION to run database tests.";
        }
    }
}

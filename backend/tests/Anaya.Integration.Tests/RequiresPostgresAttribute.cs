using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// Marks a test as requiring a live PostgreSQL database. The test is skipped
/// (not failed) when INTEGRATION_TEST_CONNECTION is not set. See tests/README.md.
/// </summary>
public sealed class RequiresPostgresAttribute : FactAttribute
{
    public RequiresPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION")))
        {
            Skip = "Set INTEGRATION_TEST_CONNECTION to run database tests.";
        }
    }
}

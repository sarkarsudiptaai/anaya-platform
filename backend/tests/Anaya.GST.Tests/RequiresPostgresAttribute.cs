using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// Marks a test as requiring a live PostgreSQL database. The test is skipped
/// (not failed) when GST_TEST_CONNECTION is not set. See tests/README.md.
/// </summary>
public sealed class RequiresPostgresAttribute : FactAttribute
{
    public RequiresPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GST_TEST_CONNECTION")))
        {
            Skip = "Set GST_TEST_CONNECTION to run database tests.";
        }
    }
}

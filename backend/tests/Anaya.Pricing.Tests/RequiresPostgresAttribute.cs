using Xunit;

namespace Anaya.Pricing.Tests;

/// <summary>
/// Marks a test as requiring a live PostgreSQL database. The test is skipped
/// (not failed) when PRICING_TEST_CONNECTION is not set.
/// </summary>
public sealed class RequiresPostgresAttribute : FactAttribute
{
    public RequiresPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PRICING_TEST_CONNECTION")))
        {
            Skip = "Set PRICING_TEST_CONNECTION to run database tests.";
        }
    }
}

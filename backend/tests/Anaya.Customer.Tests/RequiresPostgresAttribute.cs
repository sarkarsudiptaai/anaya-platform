using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// Marks a test as requiring a live PostgreSQL database. The test is skipped
/// (not failed) when CUSTOMER_TEST_CONNECTION is not set. See tests/README.md.
/// </summary>
public sealed class RequiresPostgresAttribute : FactAttribute
{
    public RequiresPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CUSTOMER_TEST_CONNECTION")))
        {
            Skip = "Set CUSTOMER_TEST_CONNECTION to run database tests.";
        }
    }
}

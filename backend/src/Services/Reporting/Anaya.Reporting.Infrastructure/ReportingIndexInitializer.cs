using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// Creates the Mongo indexes at startup (<see cref="ReportingDbContext.EnsureIndexesAsync"/>).
/// Runs in the background and never crashes the API: if Mongo is down it
/// logs a warning and retries every 30 seconds, up to 10 attempts, then
/// gives up quietly (the next restart tries again). Index creation must
/// not block startup — the API has to start and answer /health/ready 503
/// while Mongo is still down.
/// </summary>
public sealed class ReportingIndexInitializer : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private const int MaxAttempts = 10;

    private readonly IServiceProvider _services;
    private readonly ILogger<ReportingIndexInitializer> _logger;

    public ReportingIndexInitializer(IServiceProvider services, ILogger<ReportingIndexInitializer> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var scope = _services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
                await db.EnsureIndexesAsync(stoppingToken);
                _logger.LogInformation("Reporting Mongo indexes are in place.");
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Reporting index creation failed (attempt {Attempt}/{MaxAttempts}); retrying in {Delay}s.",
                    attempt, MaxAttempts, RetryDelay.TotalSeconds);
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        _logger.LogWarning("Reporting index creation gave up after {MaxAttempts} attempts; indexes will be created on the next restart.", MaxAttempts);
    }
}

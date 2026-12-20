using Anaya.Inventory.Application.Commands.Reservations;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace Anaya.Inventory.Infrastructure;
/// <summary>S-E8.8: scheduled reservation expiry sweep (15 min). Cross-tenant
/// via IExpiredReservationSweep; never crashes the API.</summary>
public sealed class ReservationExpiryWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<ReservationExpiryWorker> _logger;
    public ReservationExpiryWorker(IServiceProvider services, ILogger<ReservationExpiryWorker> logger)
    { _services = services; _logger = logger; }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                await sender.Send(new ExpireReservationsCommand(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogWarning(ex, "Reservation expiry sweep failed; will retry."); }
            try { await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

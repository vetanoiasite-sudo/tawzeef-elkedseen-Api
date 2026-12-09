using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Application.BackgroundJobs;

/// <summary>Runs UnpaidJobAdvertisements every 5 minutes (same cadence as the expiry job) — warns
/// before the 3-day payment deadline and stops the ads that passed it unpaid.</summary>
public class UnpaidJobAdvertisementService(
    IServiceScopeFactory scopeFactory,
    ILogger<UnpaidJobAdvertisementService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        await RunOnceAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();
            await UnpaidJobAdvertisements.RunAsync(uow, notifications, DateTime.UtcNow, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down — not an error.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unpaid job advertisement tick failed — will retry on the next interval.");
        }
    }
}

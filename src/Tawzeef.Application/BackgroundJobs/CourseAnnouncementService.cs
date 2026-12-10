using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tawzeef.Application.Features.Courses;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Application.BackgroundJobs;

/// <summary>El-Kedseen 2026-12-10: sends the "new course" notifications (CourseAnnouncements) every
/// minute, so a just-published course reaches the job seekers within a minute.</summary>
public class CourseAnnouncementService(
    IServiceScopeFactory scopeFactory,
    ILogger<CourseAnnouncementService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        await RunOnceAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
            await RunOnceAsync(stoppingToken);
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await CourseAnnouncements.RunAsync(
                scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                scope.ServiceProvider.GetRequiredService<INotificationService>(), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down — not an error.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Course announcement tick failed — will retry on the next interval.");
        }
    }
}

using Microsoft.AspNetCore.Identity;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Api.Email;

/// <summary>2026-12-16: every minute, sends the held document-review emails of anyone the office
/// stopped reviewing (HeldNotificationEmails). Runs outside a request, so the email goes straight
/// to the real sender.</summary>
public sealed class HeldEmailDigestService(IServiceScopeFactory scopes, ILogger<HeldEmailDigestService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sent = await HeldNotificationEmails.SendDueAsync(
                    scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                    scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
                    scope.ServiceProvider.GetRequiredService<IEmailSender>(),
                    DateTime.UtcNow, stoppingToken);
                if (sent > 0) logger.LogInformation("Sent {Count} held document-review email(s).", sent);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Held document-review emails failed — will retry on the next tick.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

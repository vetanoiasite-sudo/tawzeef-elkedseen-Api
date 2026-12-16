using System.Threading.Channels;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Email;

/// <summary>
/// Emails leave after the response, not during the request (2026-12-08: with real SMTP each email
/// took ~8 s, so "إرسال للمراجعة" — which notifies every reviewer of the office — kept the user
/// waiting ~20 s and looked broken).
///
/// Inside an HTTP request, <see cref="DeferredEmailSender"/> only remembers the email in the
/// request's <see cref="EmailOutbox"/>. <see cref="EmailOutboxMiddleware"/> hands the remembered
/// emails to <see cref="BackgroundEmailQueue"/> once the request finished successfully (a failed
/// request sends nothing — what it would have announced didn't happen), and
/// <see cref="EmailDispatchService"/> sends them one by one with the real sender.
/// Outside a request (the hosted expiry/follow-up jobs) emails go straight to the real sender.
/// </summary>
public sealed record OutgoingEmail(string To, string Subject, string Body);

/// <summary>Per-request list of emails waiting for the request to succeed.</summary>
public sealed class EmailOutbox
{
    private readonly List<OutgoingEmail> _pending = [];
    public bool InRequest { get; set; }
    public void Add(OutgoingEmail email) { lock (_pending) _pending.Add(email); }
    public List<OutgoingEmail> TakeAll() { lock (_pending) { var all = _pending.ToList(); _pending.Clear(); return all; } }
}

/// <summary>The <see cref="IEmailSender"/> every service gets: defers inside a request.</summary>
public sealed class DeferredEmailSender(IEmailSender realSender, EmailOutbox outbox) : IEmailSender
{
    public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        if (!outbox.InRequest) return realSender.SendAsync(toEmail, subject, body, ct);
        outbox.Add(new OutgoingEmail(toEmail, subject, body));
        return Task.CompletedTask;
    }
}

public sealed class BackgroundEmailQueue
{
    private readonly Channel<OutgoingEmail> _channel = Channel.CreateUnbounded<OutgoingEmail>(new UnboundedChannelOptions { SingleReader = true });
    public void Enqueue(OutgoingEmail email) => _channel.Writer.TryWrite(email);
    public ChannelReader<OutgoingEmail> Reader => _channel.Reader;
}

/// <summary>Which concrete sender actually delivers (SMTP, or the dev log) — chosen by AddInfrastructure.</summary>
public sealed record RealEmailSenderType(Type Type);

public sealed class EmailDispatchService(
    BackgroundEmailQueue queue, IServiceScopeFactory scopes, RealEmailSenderType realType, ILogger<EmailDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var email in queue.Reader.ReadAllAsync(stoppingToken))
                await SendAsync(email, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: still try what's already queued, so an accepted action's email isn't lost.
            while (queue.Reader.TryRead(out var email))
                await SendAsync(email, CancellationToken.None);
        }
    }

    private async Task SendAsync(OutgoingEmail email, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var sender = (IEmailSender)scope.ServiceProvider.GetRequiredService(realType.Type);
            await sender.SendAsync(email.To, email.Subject, email.Body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The real senders already log their own failures; this only guards the loop.
            logger.LogError(ex, "Queued email to {To} could not be sent", email.To);
        }
    }
}

public sealed class EmailOutboxMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, EmailOutbox outbox, BackgroundEmailQueue queue)
    {
        outbox.InRequest = true;
        await next(context);
        if (context.Response.StatusCode < 400)
            foreach (var email in outbox.TakeAll())
                queue.Enqueue(email);
    }
}

public static class DeferredEmailRegistration
{
    /// <summary>Call after AddInfrastructure (which registers the real IEmailSender).</summary>
    public static IServiceCollection AddDeferredEmail(this IServiceCollection services)
    {
        var real = services.LastOrDefault(d => d.ServiceType == typeof(IEmailSender))?.ImplementationType
            ?? throw new InvalidOperationException("AddInfrastructure must register an IEmailSender first.");
        services.AddScoped(real);
        services.AddSingleton(new RealEmailSenderType(real));
        services.AddScoped<EmailOutbox>();
        services.AddScoped<IEmailSender>(sp => new DeferredEmailSender((IEmailSender)sp.GetRequiredService(real), sp.GetRequiredService<EmailOutbox>()));
        services.AddSingleton<BackgroundEmailQueue>();
        services.AddHostedService<EmailDispatchService>();
        services.AddHostedService<HeldEmailDigestService>();
        return services;
    }
}

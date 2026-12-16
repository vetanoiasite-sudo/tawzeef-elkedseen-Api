using Microsoft.AspNetCore.Identity;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Notifications;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Notifications;

/// <summary>
/// Confirmed 2026-12-16 (product owner): the office reviews a job seeker's documents one by one,
/// and the seeker used to get one email per document — 4 or 5 in a row. Now each decision still
/// shows in the app right away, but its email is held (Notification.DeliveryStatus = Pending) and
/// they all go out as ONE email once the office is done:
///  • the whole profile gets approved or rejected — that email carries the list along, or
///  • no new decision for that person in <see cref="QuietPeriod"/> (the office stopped, e.g.
///    after rejecting a document) — <see cref="SendDueAsync"/>, run every minute by the API.
/// Same for the data-entry staff copies of a worker's document results.
/// </summary>
public static class HeldNotificationEmails
{
    public static readonly TimeSpan QuietPeriod = TimeSpan.FromMinutes(10);

    public static bool IsHeld(string eventType) =>
        eventType.StartsWith("JobSeekerDocument.") || eventType.StartsWith("DataEntry.JobSeekerDocument.");

    /// <summary>The events that end a review — their email takes the held results with it.</summary>
    public static bool ClosesReview(string eventType) => eventType is
        "JobSeekerProfile.Approved" or "JobSeekerProfile.Rejected"
        or "DataEntry.JobSeekerProfile.Approved" or "DataEntry.JobSeekerProfile.Rejected";

    /// <summary>One line per document (its latest decision), grouped by office when more than one.</summary>
    public static async Task<string> BuildListAsync(IUnitOfWork uow, IReadOnlyCollection<Notification> held, CancellationToken ct)
    {
        var latest = held
            .OrderBy(n => n.CreatedAt)
            .GroupBy(n => n.RelatedType == nameof(JobSeekerDocument) && n.RelatedId is not null ? $"d:{n.RelatedId}" : $"n:{n.Id}")
            .Select(g => g.Last())
            .OrderBy(n => n.CreatedAt)
            .ToList();

        var officeIds = latest.Where(n => n.OfficeId is not null).Select(n => n.OfficeId!.Value).Distinct().ToList();
        if (officeIds.Count <= 1)
            return string.Join("\n", latest.Select(n => "• " + n.Message));

        var offices = await uow.Repository<EmploymentOffice>().ListAsync(o => officeIds.Contains(o.Id), ct: ct);
        return string.Join("\n\n", latest.GroupBy(n => n.OfficeId).Select(g =>
        {
            var office = offices.FirstOrDefault(o => o.Id == g.Key);
            var heading = office is null ? "" : $"من {office.ArName ?? office.Name}:\n";
            return heading + string.Join("\n", g.Select(n => "• " + n.Message));
        }));
    }

    public static bool AnyRejected(IEnumerable<Notification> held) => held.Any(n => n.EventType.EndsWith(".Rejected"));

    /// <summary>Sends the held results of everyone whose last decision is older than the quiet period.</summary>
    public static async Task<int> SendDueAsync(
        IUnitOfWork uow, UserManager<ApplicationUser> userManager, IEmailSender emailSender, DateTime now, CancellationToken ct)
    {
        var held = await uow.Repository<Notification>().ListAsync(n => n.DeliveryStatus == NotificationDeliveryStatus.Pending, ct: ct);
        var sent = 0;
        foreach (var group in held.GroupBy(n => n.RecipientUserId))
        {
            if (group.Max(n => n.CreatedAt) > now - QuietPeriod) continue;
            var list = group.ToList();

            var recipient = await userManager.FindByIdAsync(group.Key.ToString());
            if (!string.IsNullOrWhiteSpace(recipient?.Email))
            {
                var forStaff = list.All(n => n.EventType.StartsWith("DataEntry."));
                var subject = forStaff ? "نتيجة مراجعة مستندات العمال" : "نتيجة مراجعة مستنداتك";
                var body = (forStaff ? "المكتب راجع مستندات للعمال اللي سجّلتهم:" : "المكتب راجع مستنداتك:")
                    + "\n\n" + await BuildListAsync(uow, list, ct);
                if (AnyRejected(list))
                    body += forStaff
                        ? "\n\nالمستند المرفوض لازم يترفع تاني من صفحة العامل."
                        : "\n\nالمستند المرفوض لازم ترفعه تاني من ملفك علشان المكتب يكمّل مراجعته.";
                await emailSender.SendAsync(recipient.Email, subject, body, ct);
            }

            foreach (var notification in list)
            {
                notification.DeliveryStatus = NotificationDeliveryStatus.Sent;
                uow.Repository<Notification>().Update(notification);
            }
            sent++;
        }

        if (sent > 0) await uow.SaveChangesAsync(ct);
        return sent;
    }
}

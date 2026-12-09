using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobAdvertisements;

/// <summary>
/// Confirmed 2026-12-09 (product owner): an approved job ad is published right away, but if its
/// payment isn't recorded within 3 days it stops — Status → ApprovedAwaitingPayment, so it leaves
/// the public list and nobody new can apply — until the office records the payment
/// (JobAdvertisementReviewService.ConfirmPaymentAsync brings it back). The company (owner + staff,
/// NotificationService fans "JobAdvertisement." events out to staff) is warned about a day before
/// and told when it stops; the office's payment staff are told too.
/// </summary>
public static class UnpaidJobAdvertisements
{
    public static readonly TimeSpan PaymentWindow = TimeSpan.FromDays(3);
    public static readonly TimeSpan ReminderBefore = TimeSpan.FromDays(1);

    private static readonly string[] OfficePaymentPermissions = ["advertisementpayments.record"];

    public static async Task RunAsync(IUnitOfWork uow, INotificationService notifications, DateTime now, CancellationToken ct = default)
    {
        await SendRemindersAsync(uow, notifications, now, ct);
        await StopOverdueAsync(uow, notifications, now, ct);
    }

    private static async Task SendRemindersAsync(IUnitOfWork uow, INotificationService notifications, DateTime now, CancellationToken ct)
    {
        var remindBy = now.Add(ReminderBefore);
        var due = await UnpaidAsync(uow, await uow.Repository<JobAdvertisement>().ListAsync(
            a => a.Status == JobAdvertisementStatus.Published && a.PaymentDueAt != null
                && a.PaymentDueAt > now && a.PaymentDueAt <= remindBy && a.PaymentDueReminderSentAt == null, ct: ct), ct);
        if (due.Count == 0) return;

        foreach (var ad in due)
        {
            var (employer, office) = await LoadPartiesAsync(uow, ad, ct);
            if (employer is not null)
                await notifications.CreateAsync(
                    ad.OfficeId, employer.UserId, "JobAdvertisement.PaymentDueSoon",
                    $"إعلانك \"{ad.Title}\" لسه متدفعش — لو السداد متأكدش قبل {ArabicDateFormatter.FormatDateTime(ad.PaymentDueAt!.Value)} الإعلان هيتوقف تلقائي ومش هيظهر للباحثين.{PayContact(office)}",
                    nameof(JobAdvertisement), ad.Id, ct);

            ad.PaymentDueReminderSentAt = now;
            uow.Repository<JobAdvertisement>().Update(ad);
        }

        await uow.SaveChangesAsync(ct);
    }

    private static async Task StopOverdueAsync(IUnitOfWork uow, INotificationService notifications, DateTime now, CancellationToken ct)
    {
        var overdue = await UnpaidAsync(uow, await uow.Repository<JobAdvertisement>().ListAsync(
            a => a.Status == JobAdvertisementStatus.Published && a.PaymentDueAt != null && a.PaymentDueAt <= now, ct: ct), ct);
        if (overdue.Count == 0) return;

        foreach (var ad in overdue)
        {
            ad.Status = JobAdvertisementStatus.ApprovedAwaitingPayment;
            ad.StoppedForNonPaymentAt = now;
            uow.Repository<JobAdvertisement>().Update(ad);

            var (employer, office) = await LoadPartiesAsync(uow, ad, ct);
            if (employer is not null)
            {
                await notifications.CreateAsync(
                    ad.OfficeId, employer.UserId, "JobAdvertisement.StoppedUnpaid",
                    $"إعلانك \"{ad.Title}\" اتوقف ومبقاش ظاهر للباحثين لأن سداده متأكدش خلال 3 أيام من الموافقة. أول ما المكتب يأكّد السداد هيرجع يتنشر على طول.{PayContact(office)}",
                    nameof(JobAdvertisement), ad.Id, ct);
            }
            await notifications.CreateForOfficeMembersWithPermissionAsync(
                ad.OfficeId, OfficePaymentPermissions, "JobAdvertisement.StoppedUnpaid",
                $"إعلان \"{ad.Title}\"{(employer is null ? string.Empty : $" لشركة {employer.DisplayName}")} اتوقف تلقائي لأن سداده متأكدش خلال 3 أيام. هيرجع يتنشر أول ما تأكّد السداد.",
                nameof(JobAdvertisement), ad.Id, ct);
        }

        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Drops the ads that already have a Paid payment.</summary>
    private static async Task<List<JobAdvertisement>> UnpaidAsync(IUnitOfWork uow, IReadOnlyList<JobAdvertisement> ads, CancellationToken ct)
    {
        if (ads.Count == 0) return [];
        var ids = ads.Select(a => a.Id).ToList();
        var paid = (await uow.Repository<AdvertisementPayment>().ListAsync(
                p => ids.Contains(p.JobAdvertisementId) && p.PaymentStatus == PaymentStatus.Paid, ct: ct))
            .Select(p => p.JobAdvertisementId).ToHashSet();
        return ads.Where(a => !paid.Contains(a.Id)).ToList();
    }

    private static async Task<(Employer? Employer, EmploymentOffice? Office)> LoadPartiesAsync(IUnitOfWork uow, JobAdvertisement ad, CancellationToken ct) =>
        (await uow.Repository<Employer>().FindAsync(e => e.Id == ad.EmployerId, ct: ct),
         await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad.OfficeId, ct: ct));

    private static string PayContact(EmploymentOffice? office) =>
        string.IsNullOrWhiteSpace(office?.PaymentContactPhone) ? string.Empty : $" للسداد تواصل مع {office.PaymentContactPhone}.";
}

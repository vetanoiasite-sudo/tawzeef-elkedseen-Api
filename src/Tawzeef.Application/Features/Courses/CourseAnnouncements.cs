using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Courses;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): when the office publishes a course, EVERY approved job
/// seeker of the office gets one notification (in-app + email, like every notification) — once per
/// course, even if it's unpublished and published again. Runs in the background
/// (CourseAnnouncementService) so publishing stays instant however many job seekers there are.
/// The relay of a data-entry worker's notifications to the data-entry staff is skipped for this
/// broadcast (NotifyDirectAsync), or they'd get one copy per worker.
/// </summary>
public static class CourseAnnouncements
{
    public static async Task RunAsync(IUnitOfWork uow, INotificationService notifications, CancellationToken ct)
    {
        var pending = await uow.Repository<OfficeCourse>().ListAsync(
            c => c.IsActive && c.Status == OfficeCourseStatus.Published && c.AnnouncedAt == null, ct: ct);

        foreach (var course in pending)
        {
            // Marked first: a crash halfway must never send the whole list twice.
            course.AnnouncedAt = DateTime.UtcNow;
            uow.Repository<OfficeCourse>().Update(course);
            await uow.SaveChangesAsync(ct);

            var seekerIds = (await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
                a => a.OfficeId == course.OfficeId && a.ReviewStatus == JobSeekerReviewStatus.Approved, ct: ct))
                .Select(a => a.JobSeekerId).Distinct().ToList();
            var userIds = seekerIds.Count == 0 ? [] :
                (await uow.Repository<JobSeekerProfile>().ListAsync(p => seekerIds.Contains(p.Id), ct: ct)).Select(p => p.UserId).Distinct().ToList();

            var when = course.StartDate is { } start ? $" — يبدأ يوم {start:yyyy/MM/dd}" : string.Empty;
            var message = $"كورس جديد من المكتب: \"{course.Title}\"{when}. اعرف التفاصيل وطريقة التسجيل من صفحة الكورسات.";
            foreach (var userId in userIds)
                await notifications.NotifyDirectAsync(course.OfficeId, userId, "OfficeCourse.Published", message, nameof(OfficeCourse), course.Id, ct);
            await uow.SaveChangesAsync(ct);
        }
    }
}

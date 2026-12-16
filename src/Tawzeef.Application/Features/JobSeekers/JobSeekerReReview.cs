using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

/// <summary>WORKFLOWS_AND_STATE_MACHINES.md §1: a change to an Approved job seeker's reviewable
/// content sends every Approved office application back to UnderReview and tells the office
/// reviewers. Profile edits and document uploads always did this; confirmed 2026-12-16 (product
/// owner) that adding, editing or deleting an experience, a language or a course does too —
/// before, an approved seeker could change them and the office never saw it.
/// The caller saves.</summary>
internal static class JobSeekerReReview
{
    public static async Task SendBackIfApprovedAsync(
        IUnitOfWork uow, INotificationService notificationService, Guid jobSeekerId, string whatChanged, CancellationToken ct)
    {
        var approved = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
            a => a.JobSeekerId == jobSeekerId && a.ReviewStatus == JobSeekerReviewStatus.Approved, ct: ct);
        if (approved.Count == 0) return;

        var profile = await uow.Repository<JobSeekerProfile>().GetByIdAsync(jobSeekerId, ct);
        foreach (var application in approved)
        {
            application.ReviewStatus = JobSeekerReviewStatus.UnderReview;
            uow.Repository<JobSeekerOfficeApplication>().Update(application);

            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                application.OfficeId, ["jobseekers.review"], "JobSeeker.ReSubmitted",
                $"الباحث \"{profile?.FullName}\" {whatChanged} — محتاج مراجعة تاني.",
                nameof(JobSeekerProfile), jobSeekerId, ct);
        }
    }
}

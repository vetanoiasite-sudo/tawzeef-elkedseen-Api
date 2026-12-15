using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Interviews;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class JobSeekerFollowUpService(IUnitOfWork uow, INotificationService notificationService) : IJobSeekerFollowUpService
{
    public async Task<ServiceResult> RespondToEmploymentCheckAsync(
        Guid userId, Guid officeApplicationId, RespondEmploymentCheckDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult.NotFound("مفيش بروفايل باحث عن عمل مربوط بالمستخدم ده.");

        var application = await uow.Repository<JobSeekerOfficeApplication>().FindAsync(
            a => a.Id == officeApplicationId && a.JobSeekerId == profile.Id, ct: ct);
        if (application is null) return ServiceResult.NotFound("طلب التقديم للمكتب ده مش موجود.");

        if (EmploymentStatus.IsCurrentlyEmployed(application))
            return ServiceResult.Conflict("متسجل بالفعل إنه موظف.");

        if (!dto.FoundJob)
        {
            // Still searching — ask again in a month, same cadence as the first check.
            application.NextEmploymentCheckDueAt = DateTime.UtcNow.AddMonths(1);
            uow.Repository<JobSeekerOfficeApplication>().Update(application);
            await uow.SaveChangesAsync(ct);
            return ServiceResult.Success();
        }

        var now = DateTime.UtcNow;
        await EmploymentStatus.MarkEmployedAsync(uow, profile.Id, now, ct);

        var report = new HiringFollowUpReport
        {
            Id = Guid.NewGuid(),
            OfficeId = application.OfficeId,
            JobSeekerOfficeApplicationId = application.Id,
            HiredAt = now,
            DueAt = now.AddMonths(1),
            Status = FollowUpReportStatus.PendingDue,
            SelfReported = true,
        };
        await uow.Repository<HiringFollowUpReport>().AddAsync(report, ct);

        await notificationService.CreateForOfficeAdminsAsync(
            application.OfficeId, "JobSeekerEmployment.Started",
            $"الباحث \"{profile.FullName}\" بلّغ إنه لقى شغل.", nameof(JobSeekerProfile), profile.Id, ct);

        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> RespondToHiringFollowUpAsync(
        Guid userId, Guid reportId, RespondHiringFollowUpDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult.NotFound("مفيش بروفايل باحث عن عمل مربوط بالمستخدم ده.");

        var report = await uow.Repository<HiringFollowUpReport>().FindAsync(r => r.Id == reportId && r.IsActive, ct: ct);
        if (report is null) return ServiceResult.NotFound("تقرير المتابعة ده مش موجود.");
        if (report.Status == FollowUpReportStatus.Completed) return ServiceResult.Conflict("تقرير المتابعة ده خلص بالفعل.");

        var (ownsReport, officeApplication) = await ResolveOwnershipAsync(report, profile.Id, ct);
        if (!ownsReport) return ServiceResult.NotFound("تقرير المتابعة ده مش موجود.");

        report.StillEmployed = dto.StillEmployed;
        report.Notes = dto.Notes?.Trim();
        report.Status = FollowUpReportStatus.Completed;
        report.CompletedAt = DateTime.UtcNow;
        uow.Repository<HiringFollowUpReport>().Update(report);

        if (!dto.StillEmployed && officeApplication is not null)
        {
            await EmploymentStatus.MarkLeftJobAsync(uow, profile.Id, DateTime.UtcNow, dto.Notes?.Trim(), ct);

            await notificationService.CreateForOfficeAdminsAsync(
                officeApplication.OfficeId, "JobSeekerEmployment.LeftJob",
                $"الباحث \"{profile.FullName}\" ساب شغله ورجع يدوّر على وظيفة.", nameof(JobSeekerProfile), profile.Id, ct);
        }

        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> RespondToInterviewFeedbackAsync(
        Guid userId, Guid interviewId, RespondInterviewFeedbackDto dto, CancellationToken ct = default)
    {
        if (dto.Outcome == InterviewSeekerFeedback.Pending)
            return ServiceResult.Invalid("النتيجة لازم تكون: لسه مستني، اتقبلت، أو اترفضت.");

        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult.NotFound("مفيش بروفايل باحث عن عمل مربوط بالمستخدم ده.");

        var interview = await uow.Repository<Interview>().FindAsync(i => i.Id == interviewId && i.IsActive, ct: ct);
        if (interview is null) return ServiceResult.NotFound("المقابلة دي مش موجودة.");

        var application = await uow.Repository<JobApplication>().FindAsync(
            a => a.Id == interview.JobApplicationId && a.JobSeekerId == profile.Id, ct: ct);
        if (application is null) return ServiceResult.NotFound("المقابلة دي مش موجودة.");

        interview.JobSeekerFeedbackOutcome = dto.Outcome;
        interview.JobSeekerFeedbackNotes = dto.Notes?.Trim();
        interview.JobSeekerFeedbackAt = DateTime.UtcNow;
        uow.Repository<Interview>().Update(interview);

        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    /// <summary>A report reaches this job seeker either through JobSeekerOfficeApplicationId
    /// (self-reported) or through JobApplicationId -> JobApplication.JobSeekerId (office-recorded
    /// hire) — resolve whichever is set and confirm it is actually this profile's own.</summary>
    private async Task<(bool Owns, JobSeekerOfficeApplication? OfficeApplication)> ResolveOwnershipAsync(
        HiringFollowUpReport report, Guid profileId, CancellationToken ct)
    {
        if (report.JobSeekerOfficeApplicationId is not null)
        {
            var officeApplication = await uow.Repository<JobSeekerOfficeApplication>().FindAsync(
                a => a.Id == report.JobSeekerOfficeApplicationId && a.JobSeekerId == profileId, ct: ct);
            return officeApplication is null ? (false, null) : (true, officeApplication);
        }

        if (report.JobApplicationId is not null)
        {
            var jobApplication = await uow.Repository<JobApplication>().FindAsync(
                a => a.Id == report.JobApplicationId && a.JobSeekerId == profileId, ct: ct);
            if (jobApplication is null) return (false, null);

            var officeApplication = await uow.Repository<JobSeekerOfficeApplication>().FindAsync(
                a => a.JobSeekerId == profileId && a.OfficeId == jobApplication.OfficeId, ct: ct);
            return (true, officeApplication);
        }

        return (false, null);
    }
}

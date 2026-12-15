using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Interviews;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Interviews;

public class InterviewService(IUnitOfWork uow, INotificationService notificationService) : IInterviewService
{
    private static string InterviewStatusLabel(InterviewStatus status) => status switch
    {
        InterviewStatus.Scheduled => "مجدولة",
        InterviewStatus.Completed => "تمت",
        InterviewStatus.Cancelled => "ملغاة",
        InterviewStatus.NoShow => "لم يحضر المتقدم",
        _ => status.ToString(),
    };

    public async Task<ServiceResult<InterviewDto>> ScheduleAsync(Guid userId, Guid applicationId, CreateInterviewDto dto, CancellationToken ct = default)
    {
        var (application, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<InterviewDto>.NotFound(error);
        var contactError = await CheckDirectContactAllowedAsync(application!, ct);
        if (contactError is not null) return ServiceResult<InterviewDto>.Conflict(contactError);

        // Confirmed 2026-12-03 (WORKFLOWS §8: "Scheduled → Cancelled: rescheduled away"): a cancelled
        // interview is retired so a new one can be booked — it used to block the application forever.
        var existing = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == applicationId && i.IsActive, ct: ct);
        if (existing is not null && existing.Status != InterviewStatus.Cancelled)
            return ServiceResult<InterviewDto>.Conflict("فيه مقابلة متحددة لطلب التقديم ده بالفعل.");
        if (existing is not null)
        {
            existing.IsActive = false;
            uow.Repository<Interview>().Update(existing);
        }

        var interview = new Interview
        {
            Id = Guid.NewGuid(),
            OfficeId = application!.OfficeId,
            JobApplicationId = application.Id,
            ScheduledAt = dto.ScheduledAt,
            LocationOrMeetingDetails = dto.LocationOrMeetingDetails?.Trim(),
        };
        await uow.Repository<Interview>().AddAsync(interview, ct);

        var jobSeeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == application.JobAdvertisementId, ct: ct);
        if (jobSeeker is not null)
        {
            // Confirmed 2026-12-02 (real complaint): this used to omit the location/meeting
            // details entirely and print the raw sortable date format — neither actually told the
            // job seeker what they needed to know to show up.
            var when = dto.ScheduledAt.HasValue ? ArabicDateFormatter.FormatDateTime(dto.ScheduledAt.Value) : "—";
            var whereSuffix = string.IsNullOrWhiteSpace(interview.LocationOrMeetingDetails)
                ? string.Empty
                : $" في {interview.LocationOrMeetingDetails}";
            await notificationService.CreateAsync(
                application.OfficeId, jobSeeker.UserId, "Interview.Scheduled",
                $"اتحددلك ميعاد مقابلة لوظيفة \"{ad?.Title}\" يوم {when}{whereSuffix}.",
                nameof(Interview), interview.Id, ct);
        }

        await uow.SaveChangesAsync(ct);

        return ServiceResult<InterviewDto>.Success(interview.ToDto());
    }

    public async Task<ServiceResult<InterviewDto>> UpdateAsync(Guid userId, Guid applicationId, UpdateInterviewDto dto, CancellationToken ct = default)
    {
        var (application, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<InterviewDto>.NotFound(error);
        var contactError = await CheckDirectContactAllowedAsync(application!, ct);
        if (contactError is not null) return ServiceResult<InterviewDto>.Conflict(contactError);

        var interview = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application!.Id && i.IsActive, ct: ct);
        if (interview is null) return ServiceResult<InterviewDto>.NotFound("مفيش مقابلة متحددة لطلب التقديم ده.");

        if (dto.Status.HasValue)
        {
            // WORKFLOWS_AND_STATE_MACHINES.md §8: Scheduled -> one of the three terminal states; no
            // transition out of a terminal state once reached.
            if (interview.Status != InterviewStatus.Scheduled)
                return ServiceResult<InterviewDto>.Conflict("المقابلة دي وصلت لحالة نهائية بالفعل.");
            if (dto.Status.Value == InterviewStatus.Scheduled)
                return ServiceResult<InterviewDto>.Invalid("الحالة ينفع تتغيّر بس لـ: تمت، اتلغت، أو ماحضرش.");
            // 2026-12-15: same rule as ApplicationFlowService — what happened only after the time.
            if (dto.Status.Value is InterviewStatus.Completed or InterviewStatus.NoShow
                && interview.ScheduledAt is { } scheduledAt && scheduledAt > DateTime.UtcNow)
                return ServiceResult<InterviewDto>.Conflict("مينفعش تسجّل إن المقابلة تمت أو إن المتقدم محضرش قبل ميعادها.");
            interview.Status = dto.Status.Value;

            var jobSeeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application!.JobSeekerId, ct: ct);
            var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == application!.JobAdvertisementId, ct: ct);
            if (jobSeeker is not null)
            {
                await notificationService.CreateAsync(
                    application!.OfficeId, jobSeeker.UserId, "Interview.StatusChanged",
                    $"تحديث على مقابلتك لوظيفة \"{ad?.Title}\": {InterviewStatusLabel(interview.Status)}.",
                    nameof(Interview), interview.Id, ct);
            }
        }

        if (dto.ScheduledAt.HasValue && dto.ScheduledAt != interview.ScheduledAt)
        {
            interview.ScheduledAt = dto.ScheduledAt;
            interview.ReminderSentAt = null; // the day-before reminder must fire for the NEW date
        }
        if (dto.LocationOrMeetingDetails is not null) interview.LocationOrMeetingDetails = dto.LocationOrMeetingDetails.Trim();

        uow.Repository<Interview>().Update(interview);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<InterviewDto>.Success(interview.ToDto());
    }

    /// <summary>Confirmed 2026-12-03 (RBAC_PERMISSIONS.md §0 item 9: the employer contacts the
    /// applicant directly only once the ad's payment is confirmed). An interview is direct contact —
    /// its free-text location/details went straight to the seeker by notification + email, so an
    /// unpaid employer could put a phone number there and bypass the payment gate entirely. Also
    /// refused for a withdrawn application.</summary>
    private async Task<string?> CheckDirectContactAllowedAsync(JobApplication application, CancellationToken ct)
    {
        if (application.WithdrawnAt is not null) return "الباحث سحب طلب التقديم ده.";
        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == application.JobAdvertisementId && p.PaymentStatus == PaymentStatus.Paid, ct);
        return isPaid ? null : "تحديد المقابلات بيتفتح بعد تأكيد سداد الإعلان من المكتب.";
    }

    public async Task<ServiceResult<InterviewDto>> GetAsync(Guid userId, Guid? officeId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, error) = await LoadForViewingAsync(userId, officeId, applicationId, ct);
        if (error is not null) return ServiceResult<InterviewDto>.NotFound(error);

        var interview = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application!.Id && i.IsActive, ct: ct);
        if (interview is null) return ServiceResult<InterviewDto>.NotFound("مفيش مقابلة متحددة لطلب التقديم ده.");

        return ServiceResult<InterviewDto>.Success(interview.ToDto());
    }

    public async Task<ServiceResult<InterviewReportDto>> CreateReportAsync(
        Guid userId, Guid applicationId, CreateInterviewReportDto dto, CancellationToken ct = default)
    {
        var (application, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<InterviewReportDto>.NotFound(error);

        // WORKFLOWS_AND_STATE_MACHINES.md §9.1: a report follows a Completed or NoShow interview.
        var interview = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application!.Id && i.IsActive, ct: ct);
        if (interview is null || interview.Status is not (InterviewStatus.Completed or InterviewStatus.NoShow))
            return ServiceResult<InterviewReportDto>.Conflict("لازم المقابلة تتسجل إنها تمت أو إن المرشح ماحضرش قبل ما تكتب التقرير ده.");

        var alreadyExists = await uow.Repository<InterviewReport>().AnyAsync(r => r.JobApplicationId == application!.Id && r.IsActive, ct);
        if (alreadyExists) return ServiceResult<InterviewReportDto>.Conflict("فيه تقرير مقابلة لطلب التقديم ده بالفعل.");

        var report = new InterviewReport
        {
            Id = Guid.NewGuid(),
            OfficeId = application!.OfficeId,
            JobApplicationId = application.Id,
            InterviewId = interview.Id,
            Attendance = dto.Attendance,
            InterviewResult = dto.InterviewResult?.Trim(),
            EmployerEvaluation = dto.EmployerEvaluation?.Trim(),
            Strengths = dto.Strengths?.Trim(),
            Concerns = dto.Concerns?.Trim(),
            Recommendation = dto.Recommendation?.Trim(),
            Notes = dto.Notes?.Trim(),
        };
        await uow.Repository<InterviewReport>().AddAsync(report, ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<InterviewReportDto>.Success(report.ToDto());
    }

    public async Task<ServiceResult<InterviewReportDto>> GetReportAsync(Guid userId, Guid? officeId, Guid applicationId, CancellationToken ct = default)
    {
        // interviewreports.view has no JobSeeker row in RBAC_PERMISSIONS.md §3's matrix — Office or
        // Employer only; LoadForViewingAsync's JobSeeker branch would still refuse here since no
        // report-type permission is granted to JobSeekerOwnPermissions for this code.
        var (application, error) = await LoadForViewingAsync(userId, officeId, applicationId, ct);
        if (error is not null) return ServiceResult<InterviewReportDto>.NotFound(error);

        var report = await uow.Repository<InterviewReport>().FindAsync(r => r.JobApplicationId == application!.Id && r.IsActive, ct: ct);
        if (report is null) return ServiceResult<InterviewReportDto>.NotFound("مفيش تقرير مقابلة لطلب التقديم ده.");

        return ServiceResult<InterviewReportDto>.Success(report.ToDto());
    }

    private async Task<(JobApplication? Application, string? Error)> LoadOwnedByEmployerAsync(Guid userId, Guid applicationId, CancellationToken ct)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return (null, "مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var application = await uow.Repository<JobApplication>().GetByIdAsync(applicationId, ct);
        if (application is null) return (null, "الطلب ده مش موجود.");

        var adExists = await uow.Repository<JobAdvertisement>().AnyAsync(a => a.Id == application.JobAdvertisementId && a.EmployerId == employer.Id, ct);
        return adExists ? (application, null) : (null, "الطلب ده مش موجود.");
    }

    /// <summary>Resolves whichever of the three actors is calling: Office (officeId set), Employer
    /// (own ad), or JobSeeker (own application, read-only) — RBAC_PERMISSIONS.md §3.</summary>
    private async Task<(JobApplication? Application, string? Error)> LoadForViewingAsync(
        Guid userId, Guid? officeId, Guid applicationId, CancellationToken ct)
    {
        var application = await uow.Repository<JobApplication>().GetByIdAsync(applicationId, ct);
        if (application is null) return (null, "الطلب ده مش موجود.");

        if (officeId.HasValue)
            return application.OfficeId == officeId.Value ? (application, null) : (null, "الطلب ده مش موجود.");

        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is not null)
        {
            var ownsAd = await uow.Repository<JobAdvertisement>().AnyAsync(a => a.Id == application.JobAdvertisementId && a.EmployerId == employer.Id, ct);
            return ownsAd ? (application, null) : (null, "الطلب ده مش موجود.");
        }

        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is not null)
            return application.JobSeekerId == profile.Id ? (application, null) : (null, "الطلب ده مش موجود.");

        return (null, "الطلب ده مش موجود.");
    }
}

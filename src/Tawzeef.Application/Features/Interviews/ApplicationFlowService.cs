using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Interviews;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Interviews;

/// <summary>
/// Confirmed 2026-12-09 (product owner: the old "نتيجة التواصل" dropdown + a separate
/// "المقابلة والتقارير" page were unclear). One step-by-step flow per applicant, done by the
/// company (owner or staff) once the ad is paid:
///   جديد → [حدد مقابلة] or [رفض]
///   مقابلة محددة → change the date / cancel → [سجّل نتيجة المقابلة]:
///       didn't attend | attended + rejected | attended + accepted (start date → hired)
/// A hire is recorded by the company directly (the seeker is marked employed, the one-month
/// follow-up starts, the office and the seeker are told). Every "no" reaches the seeker as a
/// gentle message without the reason. The short interview report is optional.
/// </summary>
public class ApplicationFlowService(IUnitOfWork uow, INotificationService notifications) : IApplicationFlowService
{
    private static readonly string[] OfficeHirePermissions = ["hiringfollowupreports.view"];

    // ── Reading ────────────────────────────────────────────────────────────────────────────────

    public async Task<ServiceResult<ApplicationFlowDto>> GetAsync(Guid userId, Guid? officeId, Guid applicationId, CancellationToken ct = default)
    {
        var application = await uow.Repository<JobApplication>().GetByIdAsync(applicationId, ct);
        if (application is null) return ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود.");
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == application.JobAdvertisementId, ct: ct);
        if (ad is null) return ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود.");

        var forSeeker = false;
        if (officeId.HasValue)
        {
            if (application.OfficeId != officeId.Value) return ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود.");
        }
        else
        {
            var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
            if (employer is not null)
            {
                if (ad.EmployerId != employer.Id) return ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود.");
            }
            else
            {
                var me = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
                if (me is null || me.Id != application.JobSeekerId) return ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود.");
                forSeeker = true;
            }
        }

        var seeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        var employerRow = await uow.Repository<Employer>().FindAsync(e => e.Id == ad.EmployerId, ct: ct);
        var interview = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application.Id && i.IsActive, ct: ct);
        var report = forSeeker ? null : await uow.Repository<InterviewReport>().FindAsync(r => r.JobApplicationId == application.Id && r.IsActive, ct: ct);
        var followUp = await uow.Repository<HiringFollowUpReport>().FindAsync(r => r.JobApplicationId == application.Id && r.IsActive, ct: ct);

        return ServiceResult<ApplicationFlowDto>.Success(new ApplicationFlowDto
        {
            ApplicationId = application.Id,
            JobAdvertisementId = ad.Id,
            AdTitle = ad.Title,
            EmployerDisplayName = employerRow?.DisplayName,
            JobSeekerName = seeker?.FullName ?? string.Empty,
            AppliedAt = application.AppliedAt,
            WithdrawnAt = application.WithdrawnAt,
            Stage = application.EmployerFacingStatus.ToString(),
            SeekerStatus = application.JobSeekerFacingStatus.ToString(),
            LastStatusChangedAt = application.LastStatusChangedAt,
            IsAdPaid = await IsPaidAsync(ad.Id, ct),
            Interview = interview?.ToDto(),
            Report = report?.ToDto(),
            HiredAt = application.HiredAt,
            FollowUp = followUp is null ? null : HiringFollowUpService.ToDto(followUp),
        });
    }

    // ── Company actions ────────────────────────────────────────────────────────────────────────

    /// <summary>Books the interview from جديد (or again after a cancellation / a no-show), or moves
    /// the date/place of the one already booked. The seeker is told either way.</summary>
    public async Task<ServiceResult<ApplicationFlowDto>> SetInterviewAsync(Guid userId, Guid applicationId, SetInterviewDto dto, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadForCompanyActionAsync(userId, applicationId, ct);
        if (error is not null) return error;
        if (dto.ScheduledAt is not { } when) return ServiceResult<ApplicationFlowDto>.Invalid("حدد ميعاد المقابلة.");
        if (when <= DateTime.UtcNow) return ServiceResult<ApplicationFlowDto>.Invalid("ميعاد المقابلة لازم يكون جاي، مش فات.");
        var place = dto.LocationOrMeetingDetails?.Trim();
        if (string.IsNullOrWhiteSpace(place)) return ServiceResult<ApplicationFlowDto>.Invalid("اكتب مكان المقابلة أو لينكها.");

        var stage = application!.EmployerFacingStatus;
        if (stage is not (EmployerApplicationOutcome.NotYetContacted or EmployerApplicationOutcome.ContactedInterviewScheduled
            or EmployerApplicationOutcome.DidNotAttendInterview))
            return ServiceResult<ApplicationFlowDto>.Conflict("المتقدم ده مبقاش في مرحلة المقابلة.");

        var active = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application.Id && i.IsActive, ct: ct);
        var seeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        var whenText = ArabicDateFormatter.FormatDateTime(when);

        if (stage == EmployerApplicationOutcome.ContactedInterviewScheduled && active is { Status: InterviewStatus.Scheduled })
        {
            // Reschedule — same interview, new date/place.
            active.ScheduledAt = when;
            active.LocationOrMeetingDetails = place;
            active.ReminderSentAt = null; // the day-before reminder fires for the NEW date
            uow.Repository<Interview>().Update(active);
            if (seeker is not null)
                await notifications.CreateAsync(application.OfficeId, seeker.UserId, "Interview.Scheduled",
                    $"اتغيّر ميعاد مقابلتك لوظيفة \"{ad!.Title}\" — الميعاد الجديد {whenText} في {place}.",
                    nameof(JobApplication), application.Id, ct);
        }
        else
        {
            if (active is not null)
            {
                active.IsActive = false; // retire the cancelled / no-show one, keep it as history
                uow.Repository<Interview>().Update(active);
            }
            await uow.Repository<Interview>().AddAsync(new Interview
            {
                Id = Guid.NewGuid(),
                OfficeId = application.OfficeId,
                JobApplicationId = application.Id,
                ScheduledAt = when,
                LocationOrMeetingDetails = place,
            }, ct);
            await ApplicationStages.SetAsync(uow, application, EmployerApplicationOutcome.ContactedInterviewScheduled, userId, ApplicationActorRole.Employer, ct: ct);
            if (seeker is not null)
                await notifications.CreateAsync(application.OfficeId, seeker.UserId, "Interview.Scheduled",
                    $"اتحددلك مقابلة لوظيفة \"{ad!.Title}\" يوم {whenText} في {place}. بالتوفيق!",
                    nameof(JobApplication), application.Id, ct);
        }

        await uow.SaveChangesAsync(ct);
        return await GetAsync(userId, null, application.Id, ct);
    }

    /// <summary>Cancels the booked interview; the applicant goes back to جديد.</summary>
    public async Task<ServiceResult<ApplicationFlowDto>> CancelInterviewAsync(Guid userId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadForCompanyActionAsync(userId, applicationId, ct);
        if (error is not null) return error;
        var active = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application!.Id && i.IsActive, ct: ct);
        if (application!.EmployerFacingStatus != EmployerApplicationOutcome.ContactedInterviewScheduled || active is not { Status: InterviewStatus.Scheduled })
            return ServiceResult<ApplicationFlowDto>.Conflict("مفيش مقابلة محددة للمتقدم ده.");

        active.Status = InterviewStatus.Cancelled;
        uow.Repository<Interview>().Update(active);
        await ApplicationStages.SetAsync(uow, application, EmployerApplicationOutcome.NotYetContacted, userId, ApplicationActorRole.Employer, "اتلغت المقابلة", ct);

        var seeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        if (seeker is not null)
            await notifications.CreateAsync(application.OfficeId, seeker.UserId, "Interview.StatusChanged",
                $"اتلغت مقابلتك لوظيفة \"{ad!.Title}\". لو الشركة حددت ميعاد تاني هيوصلك إشعار.",
                nameof(JobApplication), application.Id, ct);

        await uow.SaveChangesAsync(ct);
        return await GetAsync(userId, null, application.Id, ct);
    }

    /// <summary>Rejects before an interview (or instead of the booked one, which is cancelled).</summary>
    public async Task<ServiceResult<ApplicationFlowDto>> RejectAsync(Guid userId, Guid applicationId, RejectApplicantDto dto, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadForCompanyActionAsync(userId, applicationId, ct);
        if (error is not null) return error;
        var outcome = dto.Reason switch
        {
            "NotSuitable" => EmployerApplicationOutcome.ContactedRefused,
            "NoResponse" => EmployerApplicationOutcome.NoResponseAfterContact,
            "ApplicantDeclined" => EmployerApplicationOutcome.ApplicantDeclined,
            _ => (EmployerApplicationOutcome?)null,
        };
        if (outcome is null) return ServiceResult<ApplicationFlowDto>.Invalid("اختار سبب الرفض.");
        if (application!.EmployerFacingStatus is not (EmployerApplicationOutcome.NotYetContacted or EmployerApplicationOutcome.ContactedInterviewScheduled))
            return ServiceResult<ApplicationFlowDto>.Conflict("المتقدم ده اتحدد مصيره بالفعل.");

        var active = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application.Id && i.IsActive, ct: ct);
        if (active is { Status: InterviewStatus.Scheduled })
        {
            active.Status = InterviewStatus.Cancelled;
            uow.Repository<Interview>().Update(active);
        }
        await ApplicationStages.SetAsync(uow, application, outcome.Value, userId, ApplicationActorRole.Employer, dto.Notes?.Trim(), ct);
        await NotifySeekerNotSelectedAsync(application, ad!, ct);

        await uow.SaveChangesAsync(ct);
        return await GetAsync(userId, null, application.Id, ct);
    }

    /// <summary>After the interview: didn't attend, or attended and rejected / accepted (hired).</summary>
    public async Task<ServiceResult<ApplicationFlowDto>> RecordInterviewResultAsync(Guid userId, Guid applicationId, InterviewResultDto dto, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadForCompanyActionAsync(userId, applicationId, ct);
        if (error is not null) return error;
        var interview = await uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == application!.Id && i.IsActive, ct: ct);
        if (application!.EmployerFacingStatus != EmployerApplicationOutcome.ContactedInterviewScheduled || interview is not { Status: InterviewStatus.Scheduled })
            return ServiceResult<ApplicationFlowDto>.Conflict("لازم تكون فيه مقابلة محددة الأول.");
        // 2026-12-15 (product owner): the result only after the interview time — the E2E test
        // could record "اتقبل" five days before the interview. A reminder goes out once it passes.
        if (interview.ScheduledAt is { } scheduledAt && scheduledAt > DateTime.UtcNow)
            return ServiceResult<ApplicationFlowDto>.Conflict(
                $"مينفعش تسجّل نتيجة المقابلة قبل ميعادها ({ArabicDateFormatter.FormatDateTime(scheduledAt)}) — هيوصلك تنبيه أول ما الميعاد يعدّي.");
        if (dto.Attended && dto.Accepted is null) return ServiceResult<ApplicationFlowDto>.Invalid("اختار مقبول ولا مرفوض.");

        DateTime? startDate = null;
        if (dto.Attended && dto.Accepted == true)
        {
            if (dto.StartDate is not { } start) return ServiceResult<ApplicationFlowDto>.Invalid("اكتب تاريخ بداية الشغل.");
            if (start < DateTime.UtcNow.Date.AddDays(-60)) return ServiceResult<ApplicationFlowDto>.Invalid("تاريخ بداية الشغل قديم أوي.");
            if (await uow.Repository<HiringFollowUpReport>().AnyAsync(r => r.JobApplicationId == application.Id && r.IsActive, ct))
                return ServiceResult<ApplicationFlowDto>.Conflict("المتقدم ده متسجّل إنه اتعيّن بالفعل.");
            startDate = start;
        }

        var outcome = !dto.Attended ? EmployerApplicationOutcome.DidNotAttendInterview
            : dto.Accepted == true ? EmployerApplicationOutcome.Hired
            : EmployerApplicationOutcome.RejectedAfterInterview;

        interview.Status = dto.Attended ? InterviewStatus.Completed : InterviewStatus.NoShow;
        uow.Repository<Interview>().Update(interview);
        await ApplicationStages.SetAsync(uow, application, outcome, userId, ApplicationActorRole.Employer, ct: ct);

        // The short report (optional) + the evaluation the office reads — one per application.
        if (!await uow.Repository<InterviewReport>().AnyAsync(r => r.JobApplicationId == application.Id && r.IsActive, ct))
            await uow.Repository<InterviewReport>().AddAsync(new InterviewReport
            {
                Id = Guid.NewGuid(),
                OfficeId = application.OfficeId,
                JobApplicationId = application.Id,
                InterviewId = interview.Id,
                Attendance = dto.Attended ? AttendanceResult.Attended : AttendanceResult.DidNotAttend,
                InterviewResult = outcome switch
                {
                    EmployerApplicationOutcome.Hired => "مقبول",
                    EmployerApplicationOutcome.RejectedAfterInterview => "مرفوض",
                    _ => "محضرش",
                },
                Strengths = Clean(dto.Strengths),
                Concerns = Clean(dto.Concerns),
                Notes = Clean(dto.Notes),
            }, ct);
        await UpsertEvaluationAsync(application, ad!, userId, outcome switch
        {
            EmployerApplicationOutcome.Hired => ApplicantEvaluationOutcome.Suitable,
            EmployerApplicationOutcome.RejectedAfterInterview => ApplicantEvaluationOutcome.NotSuitable,
            _ => ApplicantEvaluationOutcome.DidNotAttend,
        }, Clean(dto.Notes), ct);

        var seeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == ad!.EmployerId, ct: ct);
        if (startDate is { } hiredAt)
        {
            application.HiredAt = hiredAt;
            uow.Repository<JobApplication>().Update(application);
            await EmploymentStatus.MarkEmployedAsync(uow, application.JobSeekerId, hiredAt, ct);
            await uow.Repository<HiringFollowUpReport>().AddAsync(new HiringFollowUpReport
            {
                Id = Guid.NewGuid(),
                OfficeId = application.OfficeId,
                JobApplicationId = application.Id,
                HiredAt = hiredAt,
                DueAt = hiredAt.AddMonths(1),
                Status = FollowUpReportStatus.PendingDue,
            }, ct);

            var startText = ArabicDateFormatter.FormatDate(hiredAt);
            if (seeker is not null)
                await notifications.CreateAsync(application.OfficeId, seeker.UserId, "JobApplication.StatusChanged",
                    $"مبروك! اتقبلت في وظيفة \"{ad!.Title}\" عند {employer?.DisplayName} — بداية الشغل يوم {startText}.",
                    nameof(JobApplication), application.Id, ct);
            await notifications.CreateForOfficeMembersWithPermissionAsync(application.OfficeId, OfficeHirePermissions, "JobApplication.Hired",
                $"{employer?.DisplayName} عيّنت {seeker?.FullName} في وظيفة \"{ad!.Title}\" — بداية الشغل يوم {startText}. المتابعة بعد شهر.",
                nameof(JobApplication), application.Id, ct);
        }
        else if (seeker is not null)
        {
            await NotifySeekerNotSelectedAsync(application, ad!, ct);
        }

        await uow.SaveChangesAsync(ct);
        return await GetAsync(userId, null, application.Id, ct);
    }

    /// <summary>Undo a "no" (a wrong click): back to جديد. A hire isn't undone here.</summary>
    public async Task<ServiceResult<ApplicationFlowDto>> ReopenAsync(Guid userId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, _, error) = await LoadForCompanyActionAsync(userId, applicationId, ct);
        if (error is not null) return error;
        if (!ApplicationStages.IsRejection(application!.EmployerFacingStatus))
            return ServiceResult<ApplicationFlowDto>.Conflict("المتقدم ده مش مرفوض.");

        await ApplicationStages.SetAsync(uow, application, EmployerApplicationOutcome.NotYetContacted, userId, ApplicationActorRole.Employer, "رجّعه لجديد", ct);
        await uow.SaveChangesAsync(ct);
        return await GetAsync(userId, null, application.Id, ct);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────────────

    private async Task<(JobApplication? Application, JobAdvertisement? Ad, ServiceResult<ApplicationFlowDto>? Error)> LoadForCompanyActionAsync(
        Guid userId, Guid applicationId, CancellationToken ct)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return (null, null, ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود."));
        var application = await uow.Repository<JobApplication>().GetByIdAsync(applicationId, ct);
        if (application is null) return (null, null, ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود."));
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == application.JobAdvertisementId && a.EmployerId == employer.Id, ct: ct);
        if (ad is null) return (null, null, ServiceResult<ApplicationFlowDto>.NotFound("الطلب ده مش موجود."));
        if (application.WithdrawnAt is not null) return (null, null, ServiceResult<ApplicationFlowDto>.Conflict("الباحث سحب طلب التقديم ده."));
        // Confirmed 2026-12-09: no contact (so no step) before the ad is paid.
        if (!await IsPaidAsync(ad.Id, ct))
            return (null, null, ServiceResult<ApplicationFlowDto>.Forbidden("الخطوات دي بتتفتح بعد ما المكتب يأكّد سداد الإعلان."));
        return (application, ad, null);
    }

    private Task<bool> IsPaidAsync(Guid adId, CancellationToken ct) =>
        uow.Repository<AdvertisementPayment>().AnyAsync(p => p.JobAdvertisementId == adId && p.PaymentStatus == PaymentStatus.Paid, ct);

    /// <summary>2026-12-09 (product owner): the seeker learns "no" gently, without the reason.</summary>
    private async Task NotifySeekerNotSelectedAsync(JobApplication application, JobAdvertisement ad, CancellationToken ct)
    {
        var seeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        if (seeker is null) return;
        await notifications.CreateAsync(application.OfficeId, seeker.UserId, "JobApplication.StatusChanged",
            $"شكرًا على اهتمامك بوظيفة \"{ad.Title}\". للأسف الشركة اختارت متقدمين تانيين المرة دي — بالتوفيق في اللي جاي، وفيه وظايف تانية مستنياك.",
            nameof(JobApplication), application.Id, ct);
    }

    private async Task UpsertEvaluationAsync(JobApplication application, JobAdvertisement ad, Guid userId, ApplicantEvaluationOutcome outcome, string? notes, CancellationToken ct)
    {
        var existing = await uow.Repository<ApplicantEvaluationReport>().FindAsync(r => r.JobApplicationId == application.Id && r.IsActive, ct: ct);
        if (existing is null)
        {
            await uow.Repository<ApplicantEvaluationReport>().AddAsync(new ApplicantEvaluationReport
            {
                Id = Guid.NewGuid(),
                OfficeId = application.OfficeId,
                JobApplicationId = application.Id,
                EmployerId = ad.EmployerId,
                Outcome = outcome,
                Notes = notes,
                SubmittedBy = userId,
            }, ct);
            return;
        }
        existing.Outcome = outcome;
        existing.Notes = notes ?? existing.Notes;
        existing.SubmittedBy = userId;
        existing.SubmittedAt = DateTime.UtcNow;
        uow.Repository<ApplicantEvaluationReport>().Update(existing);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public interface IApplicationFlowService
{
    Task<ServiceResult<ApplicationFlowDto>> GetAsync(Guid userId, Guid? officeId, Guid applicationId, CancellationToken ct = default);
    Task<ServiceResult<ApplicationFlowDto>> SetInterviewAsync(Guid userId, Guid applicationId, SetInterviewDto dto, CancellationToken ct = default);
    Task<ServiceResult<ApplicationFlowDto>> CancelInterviewAsync(Guid userId, Guid applicationId, CancellationToken ct = default);
    Task<ServiceResult<ApplicationFlowDto>> RejectAsync(Guid userId, Guid applicationId, RejectApplicantDto dto, CancellationToken ct = default);
    Task<ServiceResult<ApplicationFlowDto>> RecordInterviewResultAsync(Guid userId, Guid applicationId, InterviewResultDto dto, CancellationToken ct = default);
    Task<ServiceResult<ApplicationFlowDto>> ReopenAsync(Guid userId, Guid applicationId, CancellationToken ct = default);
}

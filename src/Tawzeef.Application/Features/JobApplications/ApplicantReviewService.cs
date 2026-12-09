using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Application.Features.Matching;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobApplications;

public class ApplicantReviewService(IUnitOfWork uow, IFileStorage fileStorage, INotificationService notificationService) : IApplicantReviewService
{
    /// <summary>WORKFLOWS_AND_STATE_MACHINES.md §7's mapping table. NoResponseAfterContact maps
    /// to the same seeker-facing bucket as a refusal — BUSINESS_REQUIREMENTS.md §24.E.37 leaves
    /// that case undefined, and showing a false "still pending" state is worse than this default.</summary>
    private static JobSeekerApplicationStatus MapToSeekerFacing(EmployerApplicationOutcome outcome) => outcome switch
    {
        EmployerApplicationOutcome.NotYetContacted => JobSeekerApplicationStatus.NotContacted,
        EmployerApplicationOutcome.ContactedInterviewScheduled => JobSeekerApplicationStatus.ContactedInterviewScheduled,
        EmployerApplicationOutcome.ContactedRefused => JobSeekerApplicationStatus.ContactedNotSuitable,
        EmployerApplicationOutcome.NoResponseAfterContact => JobSeekerApplicationStatus.ContactedNotSuitable,
        _ => JobSeekerApplicationStatus.NotContacted,
    };

    private static string SeekerStatusLabel(JobSeekerApplicationStatus status) => status switch
    {
        JobSeekerApplicationStatus.NotContacted => "لم يتم التواصل بعد",
        JobSeekerApplicationStatus.ContactedNotSuitable => "تم التواصل — غير مناسب",
        JobSeekerApplicationStatus.ContactedInterviewScheduled => "تم التواصل — مقابلة مجدولة",
        _ => status.ToString(),
    };

    public async Task<ServiceResult<PagedResult<ApplicantListItemDto>>> ListForEmployerAsync(
        Guid userId, Guid adId, JobApplicationQueryDto query, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<PagedResult<ApplicantListItemDto>>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == adId && a.EmployerId == employer.Id, ct: ct);
        if (ad is null) return ServiceResult<PagedResult<ApplicantListItemDto>>.NotFound("الإعلان ده مش موجود.");

        // RBAC_PERMISSIONS.md §5 — the payment-gating rule, precisely.
        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct);

        return await BuildPageAsync(ad, query, includeGatedFields: isPaid, isAdPaid: isPaid, ct);
    }

    public async Task<ServiceResult<PagedResult<ApplicantListItemDto>>> ListForOfficeAsync(
        Guid officeId, Guid adId, JobApplicationQueryDto query, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == adId && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<PagedResult<ApplicantListItemDto>>.NotFound("الإعلان ده مش موجود.");

        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct);

        // RBAC_PERMISSIONS.md §3 footnote on jobapplications.view: never payment-gated for office staff.
        return await BuildPageAsync(ad, query, includeGatedFields: true, isAdPaid: isPaid, ct);
    }

    /// <summary>Confirmed 2026-12-09 (product owner): applicants are listed best match first, each
    /// with its match percentage (JobMatchCalculator — the same rules that rank jobs for the seeker),
    /// for the company and the office alike; withdrawn applications go last. The whole ad's list is
    /// ranked, then paged, so page 2 continues page 1's order.</summary>
    private async Task<ServiceResult<PagedResult<ApplicantListItemDto>>> BuildPageAsync(
        JobAdvertisement ad, JobApplicationQueryDto query, bool includeGatedFields, bool isAdPaid, CancellationToken ct)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        var applications = await uow.Repository<JobApplication>().ListAsync(a => a.JobAdvertisementId == ad.Id, ct: ct);
        var matches = await ApplicantMatches.CalculateAsync(uow, ad, applications.Select(a => a.JobSeekerId), ct);

        var ranked = applications
            .OrderBy(a => a.WithdrawnAt is null ? 0 : 1)
            .ThenByDescending(a => matches.GetValueOrDefault(a.JobSeekerId)?.Percent ?? -1)
            .ThenByDescending(a => a.AppliedAt)
            .ToList();
        var pageItems = ranked.Skip(pageIndex * pageSize).Take(pageSize).ToList();

        var jobSeekerIds = pageItems.Select(a => a.JobSeekerId).Distinct().ToList();
        var profiles = jobSeekerIds.Count == 0 ? [] : await uow.Repository<JobSeekerProfile>().ListAsync(p => jobSeekerIds.Contains(p.Id), ct: ct);
        var profilesById = profiles.ToDictionary(p => p.Id);

        return ServiceResult<PagedResult<ApplicantListItemDto>>.Success(new PagedResult<ApplicantListItemDto>
        {
            Items = pageItems.Select(a =>
            {
                var profile = profilesById.GetValueOrDefault(a.JobSeekerId);
                var match = matches.GetValueOrDefault(a.JobSeekerId);
                var item = new ApplicantListItemDto
                {
                    ApplicationId = a.Id,
                    JobSeekerName = profile?.FullName ?? string.Empty,
                    AppliedAt = a.AppliedAt,
                    EmployerFacingStatus = a.EmployerFacingStatus.ToString(),
                    WithdrawnAt = a.WithdrawnAt,
                    MatchPercent = match?.Percent,
                    MatchedConditions = match?.Matched,
                    TotalConditions = match?.Total,
                    IsAdPaid = isAdPaid,
                };
                if (includeGatedFields && profile is not null)
                {
                    item.Phone = profile.MobileNumber;
                    item.Email = profile.Email;
                    item.CvDownloadUrl = $"/api/employer/applications/{a.Id}/cv";
                }
                return item;
            }).ToList(),
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = ranked.Count,
        });
    }

    public async Task<ServiceResult> UpdateOutcomeAsync(Guid userId, Guid applicationId, UpdateApplicationOutcomeDto dto, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult.NotFound(error);
        // Confirmed 2026-12-09 (product owner): before the ad is paid the company can't contact the
        // applicant (no phone/email/CV), so it can't record a contact result either.
        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad!.Id && p.PaymentStatus == PaymentStatus.Paid, ct);
        if (!isPaid) return ServiceResult.Forbidden("نتيجة التواصل بتتسجّل بعد ما المكتب يأكّد سداد الإعلان ده.");
        // A withdrawn application is closed — changing its outcome emailed the seeker about a job
        // they had already withdrawn from (2026-12-03).
        if (application!.WithdrawnAt is not null) return ServiceResult.Conflict("الباحث سحب طلب التقديم ده.");

        var oldEmployerStatus = (byte)application!.EmployerFacingStatus;
        var oldSeekerStatus = (byte)application.JobSeekerFacingStatus;
        var newSeekerStatus = MapToSeekerFacing(dto.Outcome);

        application.EmployerFacingStatus = dto.Outcome;
        application.JobSeekerFacingStatus = newSeekerStatus;
        application.LastStatusChangedAt = DateTime.UtcNow;
        uow.Repository<JobApplication>().Update(application);

        await uow.Repository<ApplicationStatusHistory>().AddAsync(new ApplicationStatusHistory
        {
            Id = Guid.NewGuid(),
            JobApplicationId = application.Id,
            StatusDomain = ApplicationStatusDomain.EmployerFacing,
            OldStatus = oldEmployerStatus,
            NewStatus = (byte)dto.Outcome,
            ChangedBy = userId,
            ActorRole = ApplicationActorRole.Employer,
            Notes = dto.Notes?.Trim(),
        }, ct);

        if (oldSeekerStatus != (byte)newSeekerStatus)
        {
            await uow.Repository<ApplicationStatusHistory>().AddAsync(new ApplicationStatusHistory
            {
                Id = Guid.NewGuid(),
                JobApplicationId = application.Id,
                StatusDomain = ApplicationStatusDomain.JobSeekerFacing,
                OldStatus = oldSeekerStatus,
                NewStatus = (byte)newSeekerStatus,
                ChangedBy = userId,
                ActorRole = ApplicationActorRole.Employer,
            }, ct);

            var jobSeeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
            if (jobSeeker is not null)
            {
                await notificationService.CreateAsync(
                    application.OfficeId, jobSeeker.UserId, "JobApplication.StatusChanged",
                    $"تحديث على طلبك لوظيفة \"{ad?.Title}\": {SeekerStatusLabel(newSeekerStatus)}.",
                    nameof(JobApplication), application.Id, ct);
            }
        }

        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<CvFileDto>> GetCvAsync(Guid userId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<CvFileDto>.NotFound(error);

        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad!.Id && p.PaymentStatus == PaymentStatus.Paid, ct);
        if (!isPaid)
            return ServiceResult<CvFileDto>.Forbidden("بيانات المتقدم بتتفتح بس بعد تأكيد سداد الإعلان ده.");

        // peppy-greeting-lighthouse.md's plan: "N CVs" means N distinct candidates unlocked, not N
        // total opens — re-opening an already-unlocked candidate's CV (CvViewedAt already set) is
        // always free and never re-checked against the quota. CvViewLimit null means unlimited.
        var alreadyUnlocked = application!.CvViewedAt is not null;
        if (!alreadyUnlocked && ad!.CvViewLimit is { } limit && ad.CvViewsUsed >= limit)
            return ServiceResult<CvFileDto>.Forbidden("خلصت عدد الـCVs المتاحة في باقتك لهذا الإعلان — تقدر تزوّدها من صفحة الإعلان (ترقية الباقة أو CVs زيادة).");

        // Confirmed 2026-12-02: a Cv is optional, so it may not exist at all — and even when
        // uploaded, an employer must never see one the office hasn't reviewed and approved yet
        // (same gate as every other document type, just checked here since Cv is the only one an
        // employer ever reads directly instead of through the office's own review screens).
        // Per-office review (2026-12-03): what counts is the decision of the office this ad belongs
        // to — another office rejecting the same shared CV doesn't hide it here, and vice versa.
        var cv = await uow.Repository<JobSeekerDocument>().FindAsync(
            d => d.JobSeekerId == application.JobSeekerId && d.DocumentType == JobSeekerDocumentType.Cv && d.IsActive, ct: ct);
        var approvedHere = cv is not null && (await OfficeDocumentReviews.ForOfficeAsync(uow, application.OfficeId, [cv.Id], ct))
            .GetValueOrDefault(cv.Id)?.ReviewStatus == DocumentReviewStatus.Approved;
        var document = approvedHere ? cv : null;
        if (document is null) return ServiceResult<CvFileDto>.NotFound("المتقدم ده معهوش سيرة ذاتية مرفوعة ومعتمدة.");

        if (!alreadyUnlocked)
        {
            application.CvViewedAt = DateTime.UtcNow;
            uow.Repository<JobApplication>().Update(application);

            ad!.CvViewsUsed++;
            uow.Repository<JobAdvertisement>().Update(ad);

            await uow.SaveChangesAsync(ct);
        }

        var stream = await fileStorage.OpenReadAsync(document.SecureFileReference, ct);
        return ServiceResult<CvFileDto>.Success(new CvFileDto
        {
            Content = stream,
            FileName = document.OriginalFileName,
            ContentType = document.MimeType,
        });
    }

    public async Task<ServiceResult<ApplicantProfileDto>> GetApplicantProfileAsync(Guid userId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, ad, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<ApplicantProfileDto>.NotFound(error);

        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application!.JobSeekerId, ct: ct);
        if (profile is null) return ServiceResult<ApplicantProfileDto>.NotFound("بروفايل المتقدم ده مش موجود.");

        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad!.Id && p.PaymentStatus == PaymentStatus.Paid, ct);
        var match = (await ApplicantMatches.CalculateAsync(uow, ad!, [profile.Id], ct)).GetValueOrDefault(profile.Id);

        var dto = new ApplicantProfileDto
        {
            MatchPercent = match?.Percent,
            MatchedConditions = match?.Matched,
            TotalConditions = match?.Total,
            IsAdPaid = isPaid,
            ApplicationId = application!.Id,
            JobSeekerName = profile.FullName,
            JobTitle = profile.JobTitle,
            Skills = profile.Skills,
            CareerSummary = profile.CareerSummary,
            Education = profile.Education,
            YearsOfExperience = profile.YearsOfExperience,
            CareerLevel = profile.CareerLevel?.ToString(),
            DetailedCareerLevel = profile.DetailedCareerLevel?.ToString(),
            HasComputerSkills = profile.HasComputerSkills,
            ComputerSkillsDetail = profile.ComputerSkillsDetail,
            EducationLevel = profile.EducationLevel?.ToString(),
            BasicEducationStage = profile.BasicEducationStage?.ToString(),
            IntermediateEducationTrack = profile.IntermediateEducationTrack?.ToString(),
            PostIntermediateType = profile.PostIntermediateType?.ToString(),
            PostIntermediateDetail = profile.PostIntermediateDetail,
            FacultyName = profile.FacultyName,
            Specialization = profile.Specialization,
            University = profile.University,
            GraduationYear = profile.GraduationYear,
            Languages = (await uow.Repository<JobSeekerLanguage>().ListAsync(l => l.JobSeekerId == profile.Id && l.IsActive, ct: ct))
                .OrderBy(l => l.CreationDate).Select(JobSeekerLanguageService.ToDto).ToList(),
            Experiences = (await uow.Repository<JobSeekerExperience>().ListAsync(e => e.JobSeekerId == profile.Id && e.IsActive, ct: ct))
                .OrderByDescending(e => e.StartDate).Select(JobSeekerExperienceService.ToDto).ToList(),
            HasPhoto = profile.PhotoStorageKey != null,
            EmployerFacingStatus = application.EmployerFacingStatus.ToString(),
            AppliedAt = application.AppliedAt,
        };
        if (isPaid)
        {
            dto.Phone = profile.MobileNumber;
            dto.Email = profile.Email;
            dto.CvDownloadUrl = $"/api/employer/applications/{application.Id}/cv";
        }

        return ServiceResult<ApplicantProfileDto>.Success(dto);
    }

    public async Task<ServiceResult<CvFileDto>> GetApplicantPhotoAsync(Guid userId, Guid applicationId, CancellationToken ct = default)
    {
        var (application, _, error) = await LoadOwnedByEmployerAsync(userId, applicationId, ct);
        if (error is not null) return ServiceResult<CvFileDto>.NotFound(error);

        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == application!.JobSeekerId, ct: ct);
        if (profile?.PhotoStorageKey is null) return ServiceResult<CvFileDto>.NotFound("مفيش صورة مرفوعة.");

        var stream = await fileStorage.OpenReadAsync(profile.PhotoStorageKey, ct);
        return ServiceResult<CvFileDto>.Success(new CvFileDto
        {
            Content = stream,
            FileName = profile.PhotoOriginalFileName ?? "photo",
            ContentType = profile.PhotoContentType ?? "application/octet-stream",
        });
    }

    private async Task<(JobApplication? Application, JobAdvertisement? Ad, string? Error)> LoadOwnedByEmployerAsync(Guid userId, Guid applicationId, CancellationToken ct)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return (null, null, "مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var application = await uow.Repository<JobApplication>().GetByIdAsync(applicationId, ct);
        if (application is null) return (null, null, "الطلب ده مش موجود.");

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == application.JobAdvertisementId && a.EmployerId == employer.Id, ct: ct);
        return ad is null ? (null, null, "الطلب ده مش موجود.") : (application, ad, null);
    }
}

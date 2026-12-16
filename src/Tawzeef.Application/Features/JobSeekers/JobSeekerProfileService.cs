using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class JobSeekerProfileService(
    IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration, ICvParser cvParser, INotificationService notificationService) : IJobSeekerProfileService
{
    // BUSINESS_REQUIREMENTS.md §5.1 Step 4 — PDF/JPG/PNG, confirmed 2026-11-18, size limit lowered
    // to 2 MB 2026-11-23, configurable either way. Excel added 2026-11-23, Word added 2026-11-24.
    private static readonly string[] DefaultAllowedMimeTypes =
    [
        "application/pdf",
        "image/jpeg",
        "image/png",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", // .xlsx
        "application/vnd.ms-excel", // .xls
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document", // .docx
        "application/msword", // .doc
    ];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<JobSeekerProfileDto>> GetMyProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerProfileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var documents = await uow.Repository<JobSeekerDocument>().ListAsync(d => d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(documents), ct));
    }

    public async Task<ServiceResult<JobSeekerProfileDto>> UpdateMyProfileAsync(Guid userId, UpdateJobSeekerProfileDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerProfileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var rangeError = DateRangeRules.ValidateYear(dto.GraduationYear, "سنة التخرج")
            ?? (dto.YearsOfExperience is > 40 ? "سنوات الخبرة لازم تكون من 0 لـ 40." : null);
        if (rangeError is not null) return ServiceResult<JobSeekerProfileDto>.Invalid(rangeError);

        profile.Email = dto.Email?.Trim();
        profile.Address = dto.Address?.Trim();
        profile.Governorate = dto.Governorate?.Trim();
        profile.City = dto.City?.Trim();
        profile.DateOfBirth = dto.DateOfBirth;
        profile.Education = dto.Education?.Trim();
        profile.YearsOfExperience = dto.YearsOfExperience;
        profile.Skills = dto.Skills?.Trim();
        profile.CareerSummary = dto.CareerSummary?.Trim();
        profile.JobTitle = dto.JobTitle?.Trim();
        profile.Gender = dto.Gender;
        profile.SocialStatus = dto.SocialStatus;
        // Confirmed 2026-12-02: military service doesn't apply to women.
        var conscriptionStatus = dto.Gender == Domain.Enums.Gender.Female ? null : dto.ConscriptionStatus;
        profile.ConscriptionStatus = conscriptionStatus;
        profile.ConscriptionServiceRating = conscriptionStatus == Domain.Enums.ConscriptionStatus.Completed
            ? dto.ConscriptionServiceRating
            : null;
        profile.ConscriptionExemptionReason = conscriptionStatus == Domain.Enums.ConscriptionStatus.Exempted
            ? dto.ConscriptionExemptionReason?.Trim()
            : null;
        profile.HasComputerSkills = dto.HasComputerSkills;
        profile.ComputerSkillsDetail = dto.HasComputerSkills ? dto.ComputerSkillsDetail?.Trim() : null;
        profile.CareerLevel = dto.CareerLevel;
        profile.DetailedCareerLevel = dto.DetailedCareerLevel;
        profile.EducationLevel = dto.EducationLevel;
        profile.BasicEducationStage = dto.EducationLevel == Domain.Enums.EducationLevel.Basic
            ? dto.BasicEducationStage
            : null;
        profile.IntermediateEducationTrack = dto.EducationLevel == Domain.Enums.EducationLevel.Intermediate
            ? dto.IntermediateEducationTrack
            : null;
        profile.PostIntermediateType = dto.EducationLevel == Domain.Enums.EducationLevel.PostIntermediate
            ? dto.PostIntermediateType
            : null;
        profile.PostIntermediateDetail = dto.EducationLevel == Domain.Enums.EducationLevel.PostIntermediate
            ? dto.PostIntermediateDetail?.Trim()
            : null;
        // Faculty/specialization/university/graduation year only exist for Higher/Postgraduate in
        // both the registration wizard and the profile form — cleared otherwise so switching the
        // level never leaves stale hidden values behind (confirmed 2026-12-03).
        var isUniversityLevel = dto.EducationLevel is Domain.Enums.EducationLevel.Higher or Domain.Enums.EducationLevel.Postgraduate;
        profile.FacultyName = isUniversityLevel ? dto.FacultyName?.Trim() : null;
        profile.Specialization = isUniversityLevel ? dto.Specialization?.Trim() : null;
        profile.University = isUniversityLevel ? dto.University?.Trim() : null;
        profile.GraduationYear = isUniversityLevel ? dto.GraduationYear : null;

        // WORKFLOWS_AND_STATE_MACHINES.md §1: editing an Approved profile automatically reverts it
        // to UnderReview — not a client choice. Documents are shared across every office the job
        // seeker applied to (confirmed 2026-11-24), so this reverts every one of their Approved
        // office applications, not just one.
        await RevertApprovalIfNeededAsync(profile, ct);

        uow.Repository<JobSeekerProfile>().Update(profile);
        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<JobSeekerDocument>().ListAsync(d => d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(documents), ct));
    }

    public async Task<ServiceResult<JobSeekerProfileDto>> UpdateDesiredCategoryAsync(Guid userId, UpdateDesiredCategoryDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerProfileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        profile.DesiredCategoryId = dto.DesiredCategoryId;
        uow.Repository<JobSeekerProfile>().Update(profile);
        await uow.SaveChangesAsync(ct);

        var updatedDocuments = await uow.Repository<JobSeekerDocument>().ListAsync(d => d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(updatedDocuments), ct));
    }

    public async Task<ServiceResult<JobSeekerDocumentDto>> UploadDocumentAsync(
        Guid userId,
        JobSeekerDocumentType documentType,
        Stream content,
        string originalFileName,
        string contentType,
        long fileSizeBytes,
        CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerDocumentDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var allowedMimeTypes = configuration.GetSection("Uploads:AllowedMimeTypes").Get<string[]>() ?? DefaultAllowedMimeTypes;
        if (!allowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<JobSeekerDocumentDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<JobSeekerDocumentDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousActive = await uow.Repository<JobSeekerDocument>().ListAsync(
            d => d.JobSeekerId == profile.Id && d.DocumentType == documentType && d.IsActive, ct: ct);
        foreach (var old in previousActive)
        {
            old.IsActive = false;
            uow.Repository<JobSeekerDocument>().Update(old);
        }

        // Buffered once so the same bytes can both be saved and (for a Cv) parsed for suggestions
        // — the original stream may not be seekable/re-readable a second time.
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var fileBytes = buffer.ToArray();

        var storageKey = await fileStorage.SaveAsync(new MemoryStream(fileBytes), originalFileName, contentType, ct);
        var document = new JobSeekerDocument
        {
            Id = Guid.NewGuid(),
            JobSeekerId = profile.Id,
            DocumentType = documentType,
            SecureFileReference = storageKey,
            OriginalFileName = originalFileName,
            MimeType = contentType,
            FileSizeBytes = (int)fileSizeBytes,
            ReviewStatus = DocumentReviewStatus.Pending,
        };
        await uow.Repository<JobSeekerDocument>().AddAsync(document, ct);

        // Same automatic revert as a profile edit (WORKFLOWS_AND_STATE_MACHINES.md §1).
        await RevertApprovalIfNeededAsync(profile, ct);

        await uow.SaveChangesAsync(ct);

        var dto = document.ToDto();
        if (documentType == JobSeekerDocumentType.Cv)
        {
            // Suggestions only — never written to the profile here. The job seeker reviews/edits
            // them in the profile form and saves explicitly via UpdateMyProfileAsync.
            var suggestion = await cvParser.TryParseAsync(fileBytes, contentType, ct);
            dto.SuggestedJobTitle = suggestion?.SuggestedJobTitle;
            dto.SuggestedYearsOfExperience = suggestion?.SuggestedYearsOfExperience;
        }

        return ServiceResult<JobSeekerDocumentDto>.Success(dto);
    }

    public async Task<ServiceResult<JobSeekerProfileDto>> SubmitForReviewAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerProfileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var activeDocuments = await uow.Repository<JobSeekerDocument>().ListAsync(d => d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        var presentTypes = activeDocuments.Select(d => d.DocumentType).ToHashSet();
        var missing = JobSeekerRequiredDocuments.Types.Where(t => !presentTypes.Contains(t)).ToList();
        if (missing.Count > 0)
            return ServiceResult<JobSeekerProfileDto>.Invalid($"ارفع كل المستندات المطلوبة الأول — الناقص: {string.Join(", ", missing)}.");

        // 2026-12-08: the office only receives a complete profile (JobSeekerRequiredFields).
        var missingFields = await MissingRequiredFieldsAsync(profile, ct);
        if (missingFields.Count > 0)
            return ServiceResult<JobSeekerProfileDto>.Invalid(JobSeekerRequiredFields.Message(missingFields));

        // Confirmed 2026-11-24: documents are shared, so this one action pushes every office this
        // job seeker is still Draft/Rejected at into Submitted, instead of a single profile field.
        var pending = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
            a => a.JobSeekerId == profile.Id && (a.ReviewStatus == JobSeekerReviewStatus.Draft || a.ReviewStatus == JobSeekerReviewStatus.Rejected), ct: ct);

        // El-Kedseen (2026-12-10): one office, nothing to pick — a profile that somehow has no row
        // for it yet (the old "apply to another office" covered that) is sent to it right here.
        if (pending.Count == 0
            && !await uow.Repository<JobSeekerOfficeApplication>().AnyAsync(a => a.JobSeekerId == profile.Id, ct)
            && await TheOffice.GetAsync(uow, ct) is { } theOffice)
        {
            await uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
            {
                Id = Guid.NewGuid(),
                JobSeekerId = profile.Id,
                OfficeId = theOffice.Id,
                ReviewStatus = JobSeekerReviewStatus.Submitted,
            }, ct);
            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                theOffice.Id, ["jobseekers.review"], "JobSeeker.Submitted",
                $"باحث عن عمل جديد قدّم ملفه للمراجعة: \"{profile.FullName}\".",
                nameof(JobSeekerProfile), profile.Id, ct);
            await uow.SaveChangesAsync(ct);
            return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(activeDocuments), ct));
        }

        if (pending.Count == 0)
            return ServiceResult<JobSeekerProfileDto>.Conflict("ملفك اتبعت للمكتب قبل كده.");

        foreach (var application in pending)
        {
            application.ReviewStatus = JobSeekerReviewStatus.Submitted;
            application.RejectionReason = null; // WORKFLOWS_AND_STATE_MACHINES.md §1: Rejected -> Submitted clears the reason.
            uow.Repository<JobSeekerOfficeApplication>().Update(application);

            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                application.OfficeId, ["jobseekers.review"], "JobSeeker.Submitted",
                $"باحث عن عمل جديد قدّم ملفه للمراجعة: \"{profile.FullName}\".",
                nameof(JobSeekerProfile), profile.Id, ct);
        }
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(activeDocuments), ct));
    }

    public async Task<ServiceResult<List<JobSeekerOfficeStatusDto>>> GetMyOfficeApplicationsAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<List<JobSeekerOfficeStatusDto>>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        return ServiceResult<List<JobSeekerOfficeStatusDto>>.Success(await BuildOfficeStatusListAsync(profile.Id, ct));
    }

    public async Task<ServiceResult<JobSeekerProfileDto>> UploadPhotoAsync(
        Guid userId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerProfileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        string[] allowedPhotoMimeTypes = ["image/jpeg", "image/png"];
        if (!allowedPhotoMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<JobSeekerProfileDto>.Invalid("نوع الملف ده مش مدعوم — الصورة الشخصية لازم تكون JPG أو PNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<JobSeekerProfileDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousStorageKey = profile.PhotoStorageKey;

        var storageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        profile.PhotoStorageKey = storageKey;
        profile.PhotoOriginalFileName = originalFileName;
        profile.PhotoContentType = contentType;
        uow.Repository<JobSeekerProfile>().Update(profile);
        await uow.SaveChangesAsync(ct);

        if (previousStorageKey is not null)
            await fileStorage.DeleteAsync(previousStorageKey, ct);

        var documents = await uow.Repository<JobSeekerDocument>().ListAsync(d => d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        return ServiceResult<JobSeekerProfileDto>.Success(await WithCategoryNameAsync(profile.ToDto(documents), ct));
    }

    /// <summary>Lets the job seeker view/download their own already-uploaded document — the
    /// upload endpoint only ever returns metadata, never the file itself back.</summary>
    public async Task<ServiceResult<JobSeekerDocumentFileDto>> GetDocumentFileAsync(Guid userId, Guid documentId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerDocumentFileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var document = await uow.Repository<JobSeekerDocument>().FindAsync(
            d => d.Id == documentId && d.JobSeekerId == profile.Id && d.IsActive, ct: ct);
        if (document is null) return ServiceResult<JobSeekerDocumentFileDto>.NotFound("المستند ده مش موجود.");

        var stream = await fileStorage.OpenReadAsync(document.SecureFileReference, ct);
        return ServiceResult<JobSeekerDocumentFileDto>.Success(new JobSeekerDocumentFileDto
        {
            Content = stream,
            FileName = document.OriginalFileName,
            ContentType = document.MimeType,
        });
    }

    public async Task<ServiceResult<JobSeekerDocumentFileDto>> GetPhotoAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerDocumentFileDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");
        if (profile.PhotoStorageKey is null) return ServiceResult<JobSeekerDocumentFileDto>.NotFound("مفيش صورة محفوظة.");

        var stream = await fileStorage.OpenReadAsync(profile.PhotoStorageKey, ct);
        return ServiceResult<JobSeekerDocumentFileDto>.Success(new JobSeekerDocumentFileDto
        {
            Content = stream,
            FileName = profile.PhotoOriginalFileName ?? "photo",
            ContentType = profile.PhotoContentType ?? "application/octet-stream",
        });
    }

    /// <summary>2026-12-16: the job seeker's own profile (and the data-entry worker's, which reuses
    /// these methods) showed the sector as "مضافش" even when it was set — only the office view used
    /// to fill DesiredCategoryName.</summary>
    private async Task<JobSeekerProfileDto> WithCategoryNameAsync(JobSeekerProfileDto dto, CancellationToken ct)
    {
        if (dto.DesiredCategoryId is { } categoryId)
            dto.DesiredCategoryName = (await uow.Repository<JobCategory>().FindAsync(c => c.Id == categoryId, ct: ct))?.Name;
        return dto;
    }

    private async Task<List<string>> MissingRequiredFieldsAsync(JobSeekerProfile profile, CancellationToken ct)
    {
        var categoryName = profile.DesiredCategoryId is { } categoryId
            ? (await uow.Repository<JobCategory>().FindAsync(c => c.Id == categoryId, ct: ct))?.Name
            : null;
        return JobSeekerRequiredFields.Missing(profile, categoryName);
    }


    private async Task<List<JobSeekerOfficeStatusDto>> BuildOfficeStatusListAsync(Guid jobSeekerId, CancellationToken ct)
    {
        var applications = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(a => a.JobSeekerId == jobSeekerId, ct: ct);
        var appliedOfficeIds = applications.Select(a => a.OfficeId).ToHashSet();

        // Every currently-active office, plus any office already applied to even if it later
        // became inactive — history stays visible instead of silently disappearing.
        var offices = await uow.Repository<EmploymentOffice>().ListAsync(
            o => o.Status == OfficeStatus.Active || appliedOfficeIds.Contains(o.Id), ct: ct);
        var applicationsByOffice = applications.ToDictionary(a => a.OfficeId);

        return offices
            .Select(o => applicationsByOffice.TryGetValue(o.Id, out var a)
                ? a.ToDto(o)
                : new JobSeekerOfficeStatusDto { OfficeId = o.Id, OfficeName = o.ArName ?? o.Name, City = o.City, ReviewStatus = "NotSubmitted" })
            .OrderBy(x => x.OfficeName)
            .ToList();
    }

    private async Task RevertApprovalIfNeededAsync(JobSeekerProfile profile, CancellationToken ct)
    {
        var approved = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
            a => a.JobSeekerId == profile.Id && a.ReviewStatus == JobSeekerReviewStatus.Approved, ct: ct);
        foreach (var application in approved)
        {
            application.ReviewStatus = JobSeekerReviewStatus.UnderReview;
            uow.Repository<JobSeekerOfficeApplication>().Update(application);

            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                application.OfficeId, ["jobseekers.review"], "JobSeeker.ReSubmitted",
                $"الباحث \"{profile.FullName}\" عدّل ملفه/مستنداته — محتاج مراجعة تاني.",
                nameof(JobSeekerProfile), profile.Id, ct);
        }
    }
}

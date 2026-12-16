using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Employers;

public class EmployerProfileService(
    IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration, INotificationService notificationService) : IEmployerProfileService
{
    // Same confirmed decision as the job seeker's documents (RBAC_PERMISSIONS.md §0 item 24):
    // PDF/JPG/PNG, 2 MB, configurable. Excel added 2026-11-23, Word added 2026-11-24.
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

    public async Task<ServiceResult<EmployerProfileDto>> GetMyProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerProfileDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(documents));
    }

    public async Task<ServiceResult<EmployerProfileDto>> UpdateMyProfileAsync(Guid userId, UpdateEmployerProfileDto dto, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerProfileDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");
        var wasMissingFields = EmployerRequiredFields.Missing(employer).Count > 0;

        // 2026-12-03: the recruitment officer's name + phone are required from the employer
        // (employers registered before this have none — they fill it on their next profile save).
        var (website, websiteError) = EmployerContactRules.NormalizeWebsite(dto.Website);
        var error = websiteError
            ?? EmployerContactRules.ValidateHiringContact(dto.HiringContactName, dto.HiringContactPhone)
            ?? EmployerContactRules.ValidatePhoneIfPresent(dto.HiringContactPhone);
        if (dto.BusinessType is { } type && !Enum.IsDefined(type)) error ??= "نوع النشاط مش صحيح.";
        if (error is not null) return ServiceResult<EmployerProfileDto>.Invalid(error);

        employer.BusinessActivity = dto.BusinessActivity?.Trim();
        employer.Address = dto.Address?.Trim();
        employer.Governorate = dto.Governorate?.Trim();
        employer.City = dto.City?.Trim();
        employer.CompanyEmail = dto.CompanyEmail?.Trim();
        employer.CompanyPhone = dto.CompanyPhone?.Trim();
        employer.RepresentativeName = dto.RepresentativeName?.Trim();
        employer.RepresentativeRole = dto.RepresentativeRole?.Trim();
        if (dto.BusinessType is { } businessType) employer.BusinessType = businessType;
        employer.Website = website;
        employer.HiringContactName = dto.HiringContactName!.Trim();
        employer.HiringContactPhone = EmployerContactRules.NormalizePhone(dto.HiringContactPhone);
        employer.HiringContactEmail = string.IsNullOrWhiteSpace(dto.HiringContactEmail) ? null : dto.HiringContactEmail.Trim();

        // WORKFLOWS_AND_STATE_MACHINES.md §3: editing an Approved company profile automatically
        // reverts it to UnderReview — same rule as §1 for the job seeker. Documents are shared
        // across every office applied to (confirmed 2026-11-24), so this reverts every one of this
        // employer's Approved office applications, not just one.
        await RevertApprovalIfNeededAsync(employer, ct);

        // 2026-12-16: a company the office couldn't approve for missing data just filled it in.
        if (wasMissingFields && EmployerRequiredFields.Missing(employer).Count == 0)
        {
            var underReview = await uow.Repository<EmployerOfficeApplication>().ListAsync(
                a => a.EmployerId == employer.Id && a.VerificationStatus == EmployerVerificationStatus.UnderReview, ct: ct);
            foreach (var application in underReview)
                await notificationService.CreateForOfficeMembersWithPermissionAsync(
                    application.OfficeId, ["employers.review"], "Employer.ReSubmitted",
                    $"صاحب العمل \"{employer.DisplayName}\" كمّل بيانات شركته الناقصة — محتاج مراجعة.",
                    nameof(Employer), employer.Id, ct);
        }

        uow.Repository<Employer>().Update(employer);
        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(documents));
    }

    public async Task<ServiceResult<EmployerDocumentDto>> UploadDocumentAsync(
        Guid userId,
        EmployerDocumentType documentType,
        Stream content,
        string originalFileName,
        string contentType,
        long fileSizeBytes,
        CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerDocumentDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var allowedMimeTypes = configuration.GetSection("Uploads:AllowedMimeTypes").Get<string[]>() ?? DefaultAllowedMimeTypes;
        if (!allowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<EmployerDocumentDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<EmployerDocumentDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        if (!Enum.IsDefined(documentType))
            return ServiceResult<EmployerDocumentDto>.Invalid("نوع المستند مش صحيح.");

        var previousActive = await uow.Repository<EmployerDocument>().ListAsync(
            d => d.EmployerId == employer.Id && d.DocumentType == documentType && d.IsActive, ct: ct);
        foreach (var old in previousActive)
        {
            old.IsActive = false;
            uow.Repository<EmployerDocument>().Update(old);
        }

        var storageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        var document = new EmployerDocument
        {
            Id = Guid.NewGuid(),
            EmployerId = employer.Id,
            DocumentType = documentType,
            SecureFileReference = storageKey,
            OriginalFileName = originalFileName,
            MimeType = contentType,
            FileSizeBytes = (int)fileSizeBytes,
            ReviewStatus = DocumentReviewStatus.Pending,
        };
        await uow.Repository<EmployerDocument>().AddAsync(document, ct);

        // Same automatic revert as a profile edit (WORKFLOWS_AND_STATE_MACHINES.md §3).
        await RevertApprovalIfNeededAsync(employer, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<EmployerDocumentDto>.Success(document.ToDto());
    }

    /// <summary>Lets the employer view/download their own already-uploaded document — the upload
    /// endpoint only ever returns metadata, never the file itself back.</summary>
    public async Task<ServiceResult<EmployerDocumentFileDto>> GetDocumentFileAsync(Guid userId, Guid documentId, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerDocumentFileDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var document = await uow.Repository<EmployerDocument>().FindAsync(
            d => d.Id == documentId && d.EmployerId == employer.Id && d.IsActive, ct: ct);
        if (document is null) return ServiceResult<EmployerDocumentFileDto>.NotFound("المستند ده مش موجود.");

        var stream = await fileStorage.OpenReadAsync(document.SecureFileReference, ct);
        return ServiceResult<EmployerDocumentFileDto>.Success(new EmployerDocumentFileDto
        {
            Content = stream,
            FileName = document.OriginalFileName,
            ContentType = document.MimeType,
        });
    }

    public async Task<ServiceResult<EmployerProfileDto>> SubmitForReviewAsync(Guid userId, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerProfileDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var missingFields = EmployerRequiredFields.Missing(employer);
        if (missingFields.Count > 0)
            return ServiceResult<EmployerProfileDto>.Invalid(EmployerRequiredFields.MissingMessage(missingFields));

        var activeDocuments = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        var presentTypes = activeDocuments.Select(d => d.DocumentType).ToHashSet();
        // Required set depends on the business type (2026-12-03).
        var missing = EmployerRequiredDocuments.For(employer.BusinessType).Where(t => !presentTypes.Contains(t)).ToList();
        if (missing.Count > 0)
            return ServiceResult<EmployerProfileDto>.Invalid(
                $"ارفع كل المستندات المطلوبة الأول — الناقص: {string.Join("، ", missing.Select(EmployerRequiredDocuments.Label))}.");

        // Confirmed 2026-11-24: documents are shared, so this one action pushes every office this
        // employer is still Draft/Rejected at into Submitted, instead of a single VerificationStatus
        // field. Also covers "no office chosen yet" (nothing Draft to push forward).
        var pending = await uow.Repository<EmployerOfficeApplication>().ListAsync(
            a => a.EmployerId == employer.Id && (a.VerificationStatus == EmployerVerificationStatus.Draft || a.VerificationStatus == EmployerVerificationStatus.Rejected), ct: ct);

        // El-Kedseen (2026-12-10): one office, nothing to pick — a company that somehow has no row
        // for it yet (the old "apply to another office" covered that) is sent to it right here.
        if (pending.Count == 0
            && !await uow.Repository<EmployerOfficeApplication>().AnyAsync(a => a.EmployerId == employer.Id, ct)
            && await TheOffice.GetAsync(uow, ct) is { } theOffice)
        {
            await uow.Repository<EmployerOfficeApplication>().AddAsync(new EmployerOfficeApplication
            {
                Id = Guid.NewGuid(),
                EmployerId = employer.Id,
                OfficeId = theOffice.Id,
                VerificationStatus = EmployerVerificationStatus.Submitted,
            }, ct);
            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                theOffice.Id, ["employers.review"], "Employer.Submitted",
                $"صاحب عمل جديد قدّم ملفه للمراجعة: \"{employer.DisplayName}\".",
                nameof(Employer), employer.Id, ct);
            await uow.SaveChangesAsync(ct);
            return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(activeDocuments));
        }

        if (pending.Count == 0)
            return ServiceResult<EmployerProfileDto>.Conflict("ملف الشركة اتبعت للمكتب قبل كده.");

        foreach (var application in pending)
        {
            application.VerificationStatus = EmployerVerificationStatus.Submitted;
            application.RejectionReason = null; // Rejected -> Submitted clears the reason, same as §1.
            uow.Repository<EmployerOfficeApplication>().Update(application);

            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                application.OfficeId, ["employers.review"], "Employer.Submitted",
                $"صاحب عمل جديد قدّم ملفه للمراجعة: \"{employer.DisplayName}\".",
                nameof(Employer), employer.Id, ct);
        }
        await uow.SaveChangesAsync(ct);

        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(activeDocuments));
    }

    public async Task<ServiceResult<List<EmployerOfficeStatusDto>>> GetMyOfficeApplicationsAsync(Guid userId, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<List<EmployerOfficeStatusDto>>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        return ServiceResult<List<EmployerOfficeStatusDto>>.Success(await BuildOfficeStatusListAsync(employer.Id, ct));
    }

    private static readonly string[] LogoAllowedMimeTypes = ["image/jpeg", "image/png"];

    public async Task<ServiceResult<EmployerProfileDto>> UploadLogoAsync(
        Guid userId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == userId, ct: ct);
        if (employer is null) return ServiceResult<EmployerProfileDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        if (!LogoAllowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<EmployerProfileDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ JPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<EmployerProfileDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousStorageKey = employer.LogoStorageKey;

        employer.LogoStorageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        employer.LogoOriginalFileName = originalFileName;
        employer.LogoContentType = contentType;
        uow.Repository<Employer>().Update(employer);
        await uow.SaveChangesAsync(ct);

        // Only delete the old file once the new one is safely saved and committed — never leave a
        // gap where a crash mid-upload loses the only logo on file.
        if (previousStorageKey is not null)
            await fileStorage.DeleteAsync(previousStorageKey, ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(documents));
    }

    public async Task<EmployerDocumentFileDto?> GetLogoFileAsync(Guid employerId, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == employerId, ct: ct);
        if (employer?.LogoStorageKey is null) return null;

        var content = await fileStorage.OpenReadAsync(employer.LogoStorageKey, ct);
        return new EmployerDocumentFileDto
        {
            Content = content,
            FileName = employer.LogoOriginalFileName ?? "logo",
            ContentType = employer.LogoContentType ?? "application/octet-stream",
        };
    }

    public async Task<ServiceResult<PagedResult<PublicEmployerListItemDto>>> SearchCooperatingAsync(PublicEmployerQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        var cooperatingEmployerIds = await GetCooperatingEmployerIdsAsync(ct);
        if (cooperatingEmployerIds.Count == 0)
            return ServiceResult<PagedResult<PublicEmployerListItemDto>>.Success(new PagedResult<PublicEmployerListItemDto>
            {
                Items = [],
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = 0,
            });

        var page = await uow.Repository<Employer>().PageAsync(
            pageIndex, pageSize, e => cooperatingEmployerIds.Contains(e.Id),
            orderBy: e => e.DisplayName, ct: ct);

        return ServiceResult<PagedResult<PublicEmployerListItemDto>>.Success(new PagedResult<PublicEmployerListItemDto>
        {
            Items = page.Items.Select(ToPublicListItemDto).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult<PublicEmployerDetailDto>> GetPublicCooperatingByIdAsync(Guid id, CancellationToken ct = default)
    {
        var cooperatingEmployerIds = await GetCooperatingEmployerIdsAsync(ct);
        if (!cooperatingEmployerIds.Contains(id))
            return ServiceResult<PublicEmployerDetailDto>.NotFound("الشركة دي مش موجودة.");

        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == id, ct: ct);
        if (employer is null) return ServiceResult<PublicEmployerDetailDto>.NotFound("الشركة دي مش موجودة.");

        return ServiceResult<PublicEmployerDetailDto>.Success(new PublicEmployerDetailDto
        {
            Id = employer.Id,
            DisplayName = employer.DisplayName,
            City = employer.City,
            BusinessActivity = employer.BusinessActivity,
            LogoUrl = FileVersion.Url($"/api/employers/{employer.Id}/logo", employer.LogoStorageKey),
        });
    }

    private async Task<HashSet<Guid>> GetCooperatingEmployerIdsAsync(CancellationToken ct) =>
        (await uow.Repository<EmployerOfficeApplication>().ListAsync(
            a => a.VerificationStatus == EmployerVerificationStatus.Approved && a.CooperationStatus == EmployerCooperationStatus.Active,
            ct: ct))
            .Select(a => a.EmployerId)
            .ToHashSet();

    private static PublicEmployerListItemDto ToPublicListItemDto(Employer e) => new()
    {
        Id = e.Id,
        DisplayName = e.DisplayName,
        City = e.City,
        LogoUrl = FileVersion.Url($"/api/employers/{e.Id}/logo", e.LogoStorageKey),
    };

    private async Task<List<EmployerOfficeStatusDto>> BuildOfficeStatusListAsync(Guid employerId, CancellationToken ct)
    {
        var applications = await uow.Repository<EmployerOfficeApplication>().ListAsync(a => a.EmployerId == employerId, ct: ct);
        var appliedOfficeIds = applications.Select(a => a.OfficeId).ToHashSet();

        var offices = await uow.Repository<EmploymentOffice>().ListAsync(
            o => o.Status == OfficeStatus.Active || appliedOfficeIds.Contains(o.Id), ct: ct);
        var applicationsByOffice = applications.ToDictionary(a => a.OfficeId);

        return offices
            .Select(o => applicationsByOffice.TryGetValue(o.Id, out var a)
                ? a.ToDto(o)
                : new EmployerOfficeStatusDto { OfficeId = o.Id, OfficeName = o.ArName ?? o.Name, City = o.City, VerificationStatus = "NotSubmitted" })
            .OrderBy(x => x.OfficeName)
            .ToList();
    }

    private async Task RevertApprovalIfNeededAsync(Employer employer, CancellationToken ct)
    {
        var approved = await uow.Repository<EmployerOfficeApplication>().ListAsync(
            a => a.EmployerId == employer.Id && a.VerificationStatus == EmployerVerificationStatus.Approved, ct: ct);
        foreach (var application in approved)
        {
            application.VerificationStatus = EmployerVerificationStatus.UnderReview;
            uow.Repository<EmployerOfficeApplication>().Update(application);

            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                application.OfficeId, ["employers.review"], "Employer.ReSubmitted",
                $"صاحب العمل \"{employer.DisplayName}\" عدّل ملفه/مستنداته — محتاج مراجعة تاني.",
                nameof(Employer), employer.Id, ct);
        }
    }
}

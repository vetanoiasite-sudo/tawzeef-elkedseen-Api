using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Complaints;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Employers;

public class EmployerReviewService(IUnitOfWork uow, IFileStorage fileStorage, INotificationService notificationService) : IEmployerReviewService
{
    private static string DocumentTypeLabel(EmployerDocumentType t) => EmployerRequiredDocuments.Label(t);

    private static string BusinessTypeLabel(EmployerBusinessType t) => t switch
    {
        EmployerBusinessType.Pharmacy => "صيدلية",
        EmployerBusinessType.Shop => "محل",
        _ => "أخرى",
    };

    /// <summary>employers.viewdocuments — a reviewer streams the actual file, not just its
    /// review-status metadata. Reuses the same office+employer ownership check every other
    /// document action on this employer already goes through.</summary>
    public async Task<ServiceResult<EmployerDocumentFileDto>> GetDocumentFileAsync(
        Guid officeId, Guid employerId, Guid documentId, CancellationToken ct = default)
    {
        var (document, error) = await LoadReviewableDocumentAsync(officeId, employerId, documentId, ct);
        if (error is not null) return ServiceResult<EmployerDocumentFileDto>.NotFound(error);

        var stream = await fileStorage.OpenReadAsync(document!.SecureFileReference, ct);
        return ServiceResult<EmployerDocumentFileDto>.Success(new EmployerDocumentFileDto
        {
            Content = stream,
            FileName = document.OriginalFileName,
            ContentType = document.MimeType,
        });
    }

    public async Task<ServiceResult<PagedResult<EmployerReviewListItemDto>>> ListQueueAsync(
        Guid officeId, EmployerReviewQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        // No cross-entity join in IRepository — composed in memory, same trade-off as
        // JobSeekerReviewService.ListQueueAsync.
        var applications = await uow.Repository<EmployerOfficeApplication>().ListAsync(
            a => a.OfficeId == officeId && (!query.VerificationStatus.HasValue || a.VerificationStatus == query.VerificationStatus.Value), ct: ct);
        if (applications.Count == 0)
            return ServiceResult<PagedResult<EmployerReviewListItemDto>>.Success(new PagedResult<EmployerReviewListItemDto>
            { Items = [], PageIndex = pageIndex, PageSize = pageSize, TotalCount = 0 });

        var applicationsByEmployer = applications.ToDictionary(a => a.EmployerId);
        var employerIds = applicationsByEmployer.Keys.ToList();

        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        var searchMobile = EgyptianMobile.Normalize(search);
        // The representative's own mobile lives on the account (user name), not on Employer.
        var phoneOwnerIds = searchMobile == null
            ? []
            : (await uow.Repository<ApplicationUser>().ListAsync(u => u.PhoneNumber == searchMobile, ct: ct)).Select(u => u.Id).ToList();
        var employers = await uow.Repository<Employer>().ListAsync(
            e => employerIds.Contains(e.Id)
                && (string.IsNullOrWhiteSpace(query.DisplayName) || e.DisplayName.Contains(query.DisplayName))
                && (search == null
                    || e.DisplayName.Contains(search)
                    || e.LegalName.Contains(search)
                    || (e.RepresentativeName != null && e.RepresentativeName.Contains(search))
                    || (e.HiringContactName != null && e.HiringContactName.Contains(search))
                    || (e.CompanyEmail != null && e.CompanyEmail.Contains(search))
                    || (e.HiringContactPhone != null && e.HiringContactPhone.Contains(search))
                    || (searchMobile != null && e.HiringContactPhone == searchMobile)
                    || phoneOwnerIds.Contains(e.UserId))
                && (string.IsNullOrWhiteSpace(query.City) || (e.City != null && e.City.Contains(query.City))),
            ct: ct);

        var ordered = employers
            .OrderByDescending(e => applicationsByEmployer[e.Id].ModifiedDate ?? applicationsByEmployer[e.Id].CreationDate)
            .ToList();

        var validComplaints = ordered.Count == 0
            ? []
            : await uow.Repository<Complaint>().ListAsync(
                c => c.SubjectType == ComplaintSubjectType.Employer
                    && employerIds.Contains(c.SubjectId)
                    && c.ValidityDecision == ComplaintValidityDecision.Valid,
                ct: ct);
        var countsByEmployer = validComplaints.GroupBy(c => c.SubjectId).ToDictionary(g => g.Key, g => g.Count());

        var page = ordered.Skip(pageIndex * pageSize).Take(pageSize).ToList();

        return ServiceResult<PagedResult<EmployerReviewListItemDto>>.Success(new PagedResult<EmployerReviewListItemDto>
        {
            Items = page.Select(e => e.ToListItemDto(applicationsByEmployer[e.Id], countsByEmployer.GetValueOrDefault(e.Id, 0))).ToList(),
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = ordered.Count,
        });
    }

    public async Task<ServiceResult<EmployerProfileDto>> GetByIdAsync(Guid officeId, Guid id, CancellationToken ct = default, bool startReview = true)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, id, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);

        // Same implicit-transition convention as the job seeker review queue.
        if (startReview && application!.VerificationStatus == EmployerVerificationStatus.Submitted)
        {
            application.VerificationStatus = EmployerVerificationStatus.UnderReview;
            uow.Repository<EmployerOfficeApplication>().Update(application);
            await uow.SaveChangesAsync(ct);
        }

        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer!.Id && d.IsActive, ct: ct);
        var validComplaintCount = await CountValidComplaintsAsync(employer!.Id, ct);
        var dto = employer.ToDto(await OfficeViewAsync(officeId, documents, ct), validComplaintCount, application, office);
        dto.RepresentativeMobile = (await uow.Repository<ApplicationUser>().FindAsync(u => u.Id == employer.UserId, ct: ct))?.PhoneNumber;
        return ServiceResult<EmployerProfileDto>.Success(dto);
    }

    public async Task<ServiceResult<EmployerProfileDto>> UpdateAsync(
        Guid officeId, Guid employerId, UpdateEmployerProfileDto dto, CancellationToken ct = default)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);

        // 2026-12-03: website/phone format checked; the recruitment officer is NOT required here —
        // the office may not know it (only the employer's own form requires it).
        var (website, websiteError) = EmployerContactRules.NormalizeWebsite(dto.Website);
        var validationError = websiteError ?? EmployerContactRules.ValidatePhoneIfPresent(dto.HiringContactPhone);
        if (dto.BusinessType is { } requestedType && !Enum.IsDefined(requestedType)) validationError ??= "نوع النشاط مش صحيح.";
        if (validationError is not null) return ServiceResult<EmployerProfileDto>.Invalid(validationError);

        // Same field set as EmployerProfileService.UpdateMyProfileAsync — deliberately no
        // RevertApprovalIfNeeded here for typo fixes (this method's own doc comment explains why)...
        var previousRequired = EmployerRequiredDocuments.For(employer!.BusinessType);
        if (dto.BusinessType is { } newType) employer.BusinessType = newType;
        employer.Website = website;
        employer.HiringContactName = string.IsNullOrWhiteSpace(dto.HiringContactName) ? null : dto.HiringContactName.Trim();
        employer.HiringContactPhone = EmployerContactRules.NormalizePhone(dto.HiringContactPhone);
        employer.HiringContactEmail = string.IsNullOrWhiteSpace(dto.HiringContactEmail) ? null : dto.HiringContactEmail.Trim();

        // ...except when the office changes the business type so MORE documents become required
        // (e.g. Other -> Pharmacy): no office's approval covers what's now required, so they all go
        // back to UnderReview until the new documents are uploaded and approved.
        var newlyRequired = EmployerRequiredDocuments.For(employer.BusinessType).Except(previousRequired).ToList();
        if (newlyRequired.Count > 0)
        {
            var approvedAnywhere = await uow.Repository<EmployerOfficeApplication>().ListAsync(
                a => a.EmployerId == employer.Id && a.VerificationStatus == EmployerVerificationStatus.Approved, ct: ct);
            foreach (var approved in approvedAnywhere)
            {
                approved.VerificationStatus = EmployerVerificationStatus.UnderReview;
                uow.Repository<EmployerOfficeApplication>().Update(approved);
            }
            await notificationService.CreateAsync(
                officeId, employer.UserId, "EmployerProfile.DocumentsRequired",
                $"نوع نشاط شركتك اتحدد كـ\"{BusinessTypeLabel(employer.BusinessType)}\" — ارفع: {string.Join("، ", newlyRequired.Select(EmployerRequiredDocuments.Label))}.",
                nameof(Employer), employer.Id, ct);
        }

        employer.BusinessActivity = dto.BusinessActivity?.Trim();
        employer.Address = dto.Address?.Trim();
        employer.Governorate = dto.Governorate?.Trim();
        employer.City = dto.City?.Trim();
        employer.CompanyEmail = dto.CompanyEmail?.Trim();
        employer.CompanyPhone = dto.CompanyPhone?.Trim();
        employer.RepresentativeName = dto.RepresentativeName?.Trim();
        employer.RepresentativeRole = dto.RepresentativeRole?.Trim();

        uow.Repository<Employer>().Update(employer);
        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        var validComplaintCount = await CountValidComplaintsAsync(employer.Id, ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(await OfficeViewAsync(officeId, documents, ct), validComplaintCount, application));
    }

    private async Task<int> CountValidComplaintsAsync(Guid employerId, CancellationToken ct) =>
        await uow.Repository<Complaint>().CountAsync(
            c => c.SubjectType == ComplaintSubjectType.Employer
                && c.SubjectId == employerId
                && c.ValidityDecision == ComplaintValidityDecision.Valid,
            ct);

    public async Task<ServiceResult<EmployerDocumentDto>> ApproveDocumentAsync(
        Guid officeId, Guid reviewerId, Guid employerId, Guid documentId, CancellationToken ct = default)
    {
        var (document, error) = await LoadReviewableDocumentAsync(officeId, employerId, documentId, ct);
        if (error is not null) return ServiceResult<EmployerDocumentDto>.NotFound(error);

        // Re-review is allowed from any prior status (Pending, Approved, or Rejected) — an office
        // reviewer must be able to correct a mistaken decision, not just a Pending one.
        // Confirmed 2026-12-03 (product owner): each office reviews separately — this is THIS
        // office's decision; the document's own columns become the owner-facing summary.
        (document!.ReviewStatus, document.RejectionReason) = await OfficeDocumentReviews.RecordAsync(
            uow, document.Id, officeId, DocumentReviewStatus.Approved, null, reviewerId, ct);
        document.ReviewedBy = reviewerId;
        document.ReviewedAt = DateTime.UtcNow;
        uow.Repository<EmployerDocument>().Update(document);

        var (employer, application, _) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (employer is not null)
        {
            await notificationService.CreateAsync(
                officeId, employer.UserId, "EmployerDocument.Approved",
                $"مستند \"{DocumentTypeLabel(document.DocumentType)}\" في ملف شركتك اتوافق عليه.",
                nameof(EmployerDocument), document.Id, ct);
        }

        // No separate manual "approve the whole profile" click — this office's application
        // auto-advances the instant the last required document type is individually approved
        // (WORKFLOWS_AND_STATE_MACHINES.md §3's "every document Approved" gate still applies, just
        // checked here instead of behind a redundant extra button). Documents are shared, so every
        // other office still independently reviewing this employer is unaffected.
        if (employer is not null && application is not null && application.VerificationStatus == EmployerVerificationStatus.UnderReview)
        {
            var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
            // THIS office's approvals only (the one just recorded isn't saved yet, hence the Id check).
            var officeReviews = await OfficeDocumentReviews.ForOfficeAsync(uow, officeId, documents.Select(d => d.Id), ct);
            var approvedTypes = documents
                .Where(d => d.Id == document.Id || OfficeDocumentReviews.StatusIn(officeReviews, d.Id) == DocumentReviewStatus.Approved)
                .Select(d => d.DocumentType)
                .ToHashSet();
            var allApproved = EmployerRequiredDocuments.For(employer.BusinessType).All(approvedTypes.Contains);
            // 2026-12-16: never approve a company with missing required data — tell it what's left.
            var missingFields = EmployerRequiredFields.Missing(employer);
            if (allApproved && missingFields.Count > 0)
            {
                await notificationService.CreateAsync(
                    officeId, employer.UserId, "EmployerProfile.MissingData",
                    $"مستندات شركتك كلها اتوافق عليها، بس ملفك مش هيتوافق عليه غير لما تكمّل بيانات الشركة: {string.Join("، ", missingFields)}.",
                    nameof(Employer), employer.Id, ct);
            }
            else if (allApproved)
            {
                application.VerificationStatus = EmployerVerificationStatus.Approved;
                application.ApprovedBy = reviewerId;
                application.ApprovedAt = DateTime.UtcNow;
                application.RejectionReason = null;
                uow.Repository<EmployerOfficeApplication>().Update(application);

                await notificationService.CreateAsync(
                    officeId, employer.UserId, "EmployerProfile.Approved",
                    "ملف شركتك اتوافق عليه بالكامل في المكتب ده.",
                    nameof(Employer), employer.Id, ct);
            }
        }

        await uow.SaveChangesAsync(ct);

        return ServiceResult<EmployerDocumentDto>.Success(
            AsSeenByOffice(document, DocumentReviewStatus.Approved, null).ToDto());
    }

    public async Task<ServiceResult<EmployerDocumentDto>> RejectDocumentAsync(
        Guid officeId, Guid reviewerId, Guid employerId, Guid documentId, string reason, CancellationToken ct = default)
    {
        var (document, error) = await LoadReviewableDocumentAsync(officeId, employerId, documentId, ct);
        if (error is not null) return ServiceResult<EmployerDocumentDto>.NotFound(error);

        // Re-review allowed from any prior status — see ApproveDocumentAsync's comment above.
        // This office's decision only — other offices' decisions on the same document stand (2026-12-03).
        (document!.ReviewStatus, document.RejectionReason) = await OfficeDocumentReviews.RecordAsync(
            uow, document.Id, officeId, DocumentReviewStatus.Rejected, reason.Trim(), reviewerId, ct);
        document.ReviewedBy = reviewerId;
        document.ReviewedAt = DateTime.UtcNow;
        uow.Repository<EmployerDocument>().Update(document);

        var (employer, _, _) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (employer is not null)
        {
            await notificationService.CreateAsync(
                officeId, employer.UserId, "EmployerDocument.Rejected",
                $"مستند \"{DocumentTypeLabel(document.DocumentType)}\" اترفض — السبب: {reason.Trim()}",
                nameof(EmployerDocument), document.Id, ct);
        }

        await uow.SaveChangesAsync(ct);

        return ServiceResult<EmployerDocumentDto>.Success(
            AsSeenByOffice(document, DocumentReviewStatus.Rejected, reason.Trim()).ToDto());
    }

    public async Task<ServiceResult<EmployerProfileDto>> ApproveProfileAsync(
        Guid officeId, Guid reviewerId, Guid employerId, CancellationToken ct = default)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);
        if (application!.VerificationStatus != EmployerVerificationStatus.UnderReview)
            return ServiceResult<EmployerProfileDto>.Conflict("ملف الشركة مش تحت المراجعة.");

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer!.Id && d.IsActive, ct: ct);

        // WORKFLOWS_AND_STATE_MACHINES.md §3: can only reach Approved once every active document
        // is individually Approved.
        var officeReviews = await OfficeDocumentReviews.ForOfficeAsync(uow, officeId, documents.Select(d => d.Id), ct);
        var approvedTypes = documents
            .Where(d => OfficeDocumentReviews.StatusIn(officeReviews, d.Id) == DocumentReviewStatus.Approved)
            .Select(d => d.DocumentType).ToHashSet();
        var notReady = EmployerRequiredDocuments.For(employer!.BusinessType).Where(t => !approvedTypes.Contains(t)).ToList();
        if (notReady.Count > 0)
            return ServiceResult<EmployerProfileDto>.Invalid(
                $"لازم توافق على كل المستندات المطلوبة الأول — لسه متوافقش على: {string.Join("، ", notReady.Select(EmployerRequiredDocuments.Label))}.");

        // 2026-12-16: the required company data must be there too.
        var missingFields = EmployerRequiredFields.Missing(employer);
        if (missingFields.Count > 0)
            return ServiceResult<EmployerProfileDto>.Invalid(
                $"بيانات الشركة ناقصة: {string.Join("، ", missingFields)} — كمّلها من «تعديل» أو استنى صاحب العمل يكمّلها.");

        application.VerificationStatus = EmployerVerificationStatus.Approved;
        application.ApprovedBy = reviewerId;
        application.ApprovedAt = DateTime.UtcNow;
        application.RejectionReason = null;
        uow.Repository<EmployerOfficeApplication>().Update(application);

        await notificationService.CreateAsync(
            officeId, employer!.UserId, "EmployerProfile.Approved",
            "ملف شركتك اتوافق عليه بالكامل في المكتب ده.",
            nameof(Employer), employer.Id, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(await OfficeViewAsync(officeId, documents, ct), await CountValidComplaintsAsync(employer.Id, ct), application));
    }

    public async Task<ServiceResult<EmployerProfileDto>> RejectProfileAsync(
        Guid officeId, Guid reviewerId, Guid employerId, string reason, CancellationToken ct = default)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);
        if (application!.VerificationStatus != EmployerVerificationStatus.UnderReview)
            return ServiceResult<EmployerProfileDto>.Conflict("ملف الشركة مش تحت المراجعة.");

        application.VerificationStatus = EmployerVerificationStatus.Rejected;
        application.RejectionReason = reason.Trim();
        uow.Repository<EmployerOfficeApplication>().Update(application);

        await notificationService.CreateAsync(
            officeId, employer!.UserId, "EmployerProfile.Rejected",
            $"ملف شركتك اترفض — السبب: {application.RejectionReason}",
            nameof(Employer), employer.Id, ct);

        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(await OfficeViewAsync(officeId, documents, ct), await CountValidComplaintsAsync(employer.Id, ct), application));
    }

    public async Task<ServiceResult<EmployerProfileDto>> StopCooperationAsync(
        Guid officeId, Guid reviewerId, Guid employerId, string reason, CancellationToken ct = default)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);

        // WORKFLOWS_AND_STATE_MACHINES.md §4: Active -> Stopped only.
        if (application!.CooperationStatus != EmployerCooperationStatus.Active)
            return ServiceResult<EmployerProfileDto>.Conflict("التعاون متوقف بالفعل.");

        application.CooperationStatus = EmployerCooperationStatus.Stopped;
        application.CooperationStoppedAt = DateTime.UtcNow;
        application.CooperationStoppedReason = reason.Trim();
        uow.Repository<EmployerOfficeApplication>().Update(application);

        await uow.Repository<OfficeDecision>().AddAsync(new OfficeDecision
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            TargetType = OfficeDecisionTargetType.Employer,
            TargetId = employer!.Id,
            DecisionType = OfficeDecisionType.StopCooperation,
            Reason = reason.Trim(),
            DecidedBy = reviewerId,
        }, ct);

        await notificationService.CreateAsync(
            officeId, employer.UserId, "EmployerCooperation.Stopped",
            $"المكتب وقّف التعاون معاك — السبب: {application.CooperationStoppedReason}",
            nameof(Employer), employer.Id, ct);

        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(await OfficeViewAsync(officeId, documents, ct), await CountValidComplaintsAsync(employer.Id, ct), application));
    }

    public async Task<ServiceResult<EmployerProfileDto>> ResumeCooperationAsync(
        Guid officeId, Guid reviewerId, Guid employerId, string reason, CancellationToken ct = default)
    {
        var (employer, application, error) = await LoadReviewableEmployerWithApplicationAsync(officeId, employerId, ct);
        if (error is not null) return ServiceResult<EmployerProfileDto>.NotFound(error);

        // WORKFLOWS_AND_STATE_MACHINES.md §4: Stopped -> Active only.
        if (application!.CooperationStatus != EmployerCooperationStatus.Stopped)
            return ServiceResult<EmployerProfileDto>.Conflict("التعاون مش متوقف دلوقتي.");

        application.CooperationStatus = EmployerCooperationStatus.Active;
        application.CooperationStoppedAt = null;
        application.CooperationStoppedReason = null;
        uow.Repository<EmployerOfficeApplication>().Update(application);

        await uow.Repository<OfficeDecision>().AddAsync(new OfficeDecision
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            TargetType = OfficeDecisionTargetType.Employer,
            TargetId = employer!.Id,
            DecisionType = OfficeDecisionType.ResumeCooperation,
            Reason = reason.Trim(),
            DecidedBy = reviewerId,
        }, ct);

        await notificationService.CreateAsync(
            officeId, employer.UserId, "EmployerCooperation.Resumed",
            "التعاون بينك وبين المكتب رجع تاني.", nameof(Employer), employer.Id, ct);

        await uow.SaveChangesAsync(ct);

        var documents = await uow.Repository<EmployerDocument>().ListAsync(d => d.EmployerId == employer.Id && d.IsActive, ct: ct);
        return ServiceResult<EmployerProfileDto>.Success(employer.ToDto(await OfficeViewAsync(officeId, documents, ct), await CountValidComplaintsAsync(employer.Id, ct), application));
    }

    /// <summary>The tenant-isolation boundary for this whole file (TenantIsolationTests.cs): an
    /// office only sees an employer it has its own EmployerOfficeApplication row for — the
    /// employer itself no longer carries a single OfficeId.</summary>
    /// <summary>The documents as THIS office sees them — its own decision per document
    /// (DocumentOfficeReview), not the owner-facing summary on the row. Detached copies, mapping only.</summary>
    private async Task<List<EmployerDocument>> OfficeViewAsync(Guid officeId, IReadOnlyCollection<EmployerDocument> documents, CancellationToken ct)
    {
        var reviews = await OfficeDocumentReviews.ForOfficeAsync(uow, officeId, documents.Select(d => d.Id), ct);
        return documents.Select(d =>
        {
            var r = reviews.GetValueOrDefault(d.Id);
            return AsSeenByOffice(d, r?.ReviewStatus ?? DocumentReviewStatus.Pending, r?.RejectionReason);
        }).ToList();
    }

    private static EmployerDocument AsSeenByOffice(EmployerDocument d, DocumentReviewStatus status, string? reason) => new()
    {
        Id = d.Id,
        EmployerId = d.EmployerId,
        DocumentType = d.DocumentType,
        SecureFileReference = d.SecureFileReference,
        OriginalFileName = d.OriginalFileName,
        MimeType = d.MimeType,
        FileSizeBytes = d.FileSizeBytes,
        ReviewStatus = status,
        RejectionReason = status == DocumentReviewStatus.Rejected ? reason : null,
        UploadedAt = d.UploadedAt,
        IsActive = d.IsActive,
    };

    private async Task<(Employer? Employer, EmployerOfficeApplication? Application, string? Error)> LoadReviewableEmployerWithApplicationAsync(
        Guid officeId, Guid employerId, CancellationToken ct)
    {
        var application = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.EmployerId == employerId && a.OfficeId == officeId, ct: ct);
        if (application is null) return (null, null, "صاحب العمل ده مش موجود.");

        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == employerId, ct: ct);
        return employer is null ? (null, null, "صاحب العمل ده مش موجود.") : (employer, application, null);
    }

    private async Task<(EmployerDocument? Document, string? Error)> LoadReviewableDocumentAsync(
        Guid officeId, Guid employerId, Guid documentId, CancellationToken ct)
    {
        var hasAccess = await uow.Repository<EmployerOfficeApplication>().AnyAsync(a => a.EmployerId == employerId && a.OfficeId == officeId, ct);
        if (!hasAccess) return (null, "صاحب العمل ده مش موجود.");

        var document = await uow.Repository<EmployerDocument>().FindAsync(
            d => d.Id == documentId && d.EmployerId == employerId && d.IsActive, ct: ct);
        return document is null ? (null, "الملف ده مش موجود.") : (document, null);
    }
}

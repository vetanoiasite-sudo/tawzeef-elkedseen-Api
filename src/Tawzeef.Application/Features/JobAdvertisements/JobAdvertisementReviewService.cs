using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Matching;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobAdvertisements;

public class JobAdvertisementReviewService(
    IUnitOfWork uow, INotificationService notificationService,
    IFileStorage fileStorage, IConfiguration configuration, IAdvertisementRefundService refundService) : IJobAdvertisementReviewService
{
    // Same shared "what can an office attach" policy as every other upload in this app
    // (RBAC_PERMISSIONS.md §0 item 24) — a receipt is just as likely to be a photo as a PDF scan.
    private static readonly string[] ReceiptAllowedMimeTypes =
    [
        "application/pdf",
        "image/jpeg",
        "image/png",
    ];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<PagedResult<JobAdvertisementListItemDto>>> ListQueueAsync(
        Guid officeId, JobAdvertisementQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        // Confirmed 2026-11-30: "awaiting payment" is no longer a status (approval publishes
        // directly) — it's Published ads with no Paid AdvertisementPayment yet. Compute the paid
        // ad-id set once, up front, so it can be plugged into the same paged predicate below.
        var paidAdIds = query.AwaitingPaymentOnly == true
            ? (await uow.Repository<AdvertisementPayment>().ListAsync(
                p => p.OfficeId == officeId && p.PaymentStatus == PaymentStatus.Paid, ct: ct))
                .Select(p => p.JobAdvertisementId).ToHashSet()
            : null;

        // Search: the ad's title / job title, or the company's name.
        var search = OfficeListSearch.Clean(query.Search);
        var searchEmployerIds = search == null
            ? []
            : (await uow.Repository<Employer>().ListAsync(e => e.DisplayName.Contains(search) || e.LegalName.Contains(search), ct: ct))
                .Select(e => e.Id).ToList();

        var page = await uow.Repository<JobAdvertisement>().PageAsync(
            pageIndex,
            pageSize,
            a => a.OfficeId == officeId
                && (search == null
                    || a.Title.Contains(search)
                    || (a.RequiredJobTitle != null && a.RequiredJobTitle.Contains(search))
                    || searchEmployerIds.Contains(a.EmployerId))
                && (!query.Status.HasValue || a.Status == query.Status.Value)
                // "Awaiting payment" without a status (office dashboard) = live unpaid ads plus the
                // ones stopped for non-payment (2026-12-09) — not old ended ones.
                && (paidAdIds == null || query.Status.HasValue
                    || a.Status == JobAdvertisementStatus.Published || a.Status == JobAdvertisementStatus.ApprovedAwaitingPayment)
                && (paidAdIds == null || !paidAdIds.Contains(a.Id)),
            orderBy: a => a.CreationDate,
            descending: true,
            ct: ct);

        var employerIds = page.Items.Select(a => a.EmployerId).Distinct().ToList();
        var employers = employerIds.Count == 0
            ? []
            : await uow.Repository<Employer>().ListAsync(e => employerIds.Contains(e.Id), ct: ct);
        var namesByEmployer = employers.ToDictionary(e => e.Id, e => e.DisplayName);

        var categoryNamesById = await GetCategoryNamesByIdAsync(page.Items.Select(a => a.CategoryId), ct);

        var packageIds = page.Items.Where(a => a.JobAdvertisementPackageId.HasValue).Select(a => a.JobAdvertisementPackageId!.Value).Distinct().ToList();
        var packagesById = packageIds.Count == 0
            ? new Dictionary<Guid, JobAdvertisementPackage>()
            : (await uow.Repository<JobAdvertisementPackage>().ListAsync(p => packageIds.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);

        var pageAdIds = page.Items.Select(a => a.Id).ToList();
        var paidByAd = pageAdIds.Count == 0
            ? []
            : (await uow.Repository<AdvertisementPayment>().ListAsync(
                p => pageAdIds.Contains(p.JobAdvertisementId) && p.PaymentStatus == PaymentStatus.Paid, ct: ct))
                .ToDictionary(p => p.JobAdvertisementId);
        var refundedIds = await refundService.LoadRefundedAdIdsAsync(AdvertisementKind.Job, pageAdIds, ct);

        return ServiceResult<PagedResult<JobAdvertisementListItemDto>>.Success(new PagedResult<JobAdvertisementListItemDto>
        {
            Items = page.Items.Select(a =>
            {
                var item = a.ToListItemDto(
                    namesByEmployer.GetValueOrDefault(a.EmployerId),
                    a.CategoryId.HasValue ? categoryNamesById.GetValueOrDefault(a.CategoryId.Value) : null,
                    package: a.JobAdvertisementPackageId.HasValue ? packagesById.GetValueOrDefault(a.JobAdvertisementPackageId.Value) : null);
                var paid = paidByAd.GetValueOrDefault(a.Id);
                item.IsPaid = paid is not null;
                item.PaidAmount = paid?.Amount;
                item.PaidCurrency = paid?.Currency;
                item.IsRefunded = refundedIds.Contains(a.Id);
                return item;
            }).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    private async Task<Dictionary<Guid, string>> GetCategoryNamesByIdAsync(IEnumerable<Guid?> categoryIds, CancellationToken ct)
    {
        var ids = categoryIds.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0) return [];
        var categories = await uow.Repository<JobCategory>().ListAsync(c => ids.Contains(c.Id), ct: ct);
        return categories.ToDictionary(c => c.Id, c => c.Name);
    }

    public async Task<ServiceResult<JobAdvertisementDto>> GetByIdAsync(Guid officeId, Guid id, CancellationToken ct = default, bool startReview = true)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");

        // Same implicit-transition convention as every other review queue in this codebase.
        if (startReview && ad.Status == JobAdvertisementStatus.SubmittedForReview)
        {
            ad.Status = JobAdvertisementStatus.UnderReview;
            uow.Repository<JobAdvertisement>().Update(ad);
            await uow.SaveChangesAsync(ct);
        }

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> UpdateAsync(
        Guid officeId, Guid id, UpdateJobAdvertisementDto dto, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (!IsOfficeEditable(ad.Status))
            return ServiceResult<JobAdvertisementDto>.Conflict(OfficeEditBlockedMessage);

        var (requirements, requirementsError) = await JobAdvertisementRequirements.ValidateAsync(uow, dto, ct);
        if (requirementsError is not null) return ServiceResult<JobAdvertisementDto>.Invalid(requirementsError);

        // Reuses the exact same field-application logic as the employer's own create/update path
        // (JobAdvertisementMapping.ApplyFrom + JobAdvertisementRequirements) — deliberately no
        // Published -> UnderReview demotion here (this method's own doc comment on the interface
        // explains why). The office's own edit form never sends a package choice (that's the
        // employer's call, made once at creation — confirmed 2026-11-30), so preserve whatever
        // package the ad already carries instead of letting ApplyFrom zero it out from dto's empty Guid.
        var existingPackageId = ad.JobAdvertisementPackageId;
        ad.ApplyFrom(dto);
        ad.JobAdvertisementPackageId = existingPackageId;
        await JobAdvertisementRequirements.ApplyAsync(uow, ad, dto, requirements!, ct);
        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    /// <summary>Employer name, payment, category name, package and language requirements — the
    /// full shape every office detail response returns.</summary>
    private async Task<JobAdvertisementDto> BuildDetailDtoAsync(JobAdvertisement ad, CancellationToken ct)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == ad.EmployerId, ct: ct);
        var payment = await uow.Repository<AdvertisementPayment>().FindAsync(p => p.JobAdvertisementId == ad.Id, ct: ct);
        var dto = ad.ToDto(
            payment, employer?.DisplayName, await GetCategoryNameAsync(ad.CategoryId, ct),
            package: await LoadPackageAsync(ad.JobAdvertisementPackageId, ct),
            languages: await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct));
        if (dto.Payment is not null && payment is not null)
            dto.Payment.Refund = (await refundService.LoadForPaymentsAsync(AdvertisementKind.Job, [payment.Id], ct)).GetValueOrDefault(payment.Id);
        return dto;
    }

    public async Task<ServiceResult<List<JobCategoryDto>>> ListCategoriesAsync(CancellationToken ct = default)
    {
        var categories = await uow.Repository<JobCategory>().ListAsync(c => c.IsActive, ct: ct);
        return ServiceResult<List<JobCategoryDto>>.Success(categories
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name)
            .Select(c => new JobCategoryDto { Id = c.Id, Name = c.Name, DisplayOrder = c.DisplayOrder })
            .ToList());
    }

    public async Task<ServiceResult<JobAdvertisementDto>> AssignCategoryAsync(
        Guid officeId, Guid id, AssignJobCategoryDto dto, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (!IsOfficeEditable(ad.Status))
            return ServiceResult<JobAdvertisementDto>.Conflict(OfficeEditBlockedMessage);

        var (category, requiredJobTitle, error) = await JobAdvertisementRequirements.ValidateCategoryAndTitleAsync(
            uow, dto.CategoryId, dto.RequiredJobTitle, ct);
        if (error is not null) return ServiceResult<JobAdvertisementDto>.Invalid(error);

        ad.CategoryId = category!.Id;
        ad.RequiredJobTitle = requiredJobTitle;
        if (!JobAdvertisementRequirements.IsEngineering(category)) ad.RequiredDetailedCareerLevel = null;
        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    /// <summary>Confirmed 2026-12-03: the office edits ads that are in its hands (submitted, under
    /// review) or live (published/paused) — never the employer's own Draft/Rejected copy, nor a
    /// Closed/Expired ad's history.</summary>
    private static bool IsOfficeEditable(JobAdvertisementStatus status) => status is
        JobAdvertisementStatus.SubmittedForReview or JobAdvertisementStatus.UnderReview
        or JobAdvertisementStatus.Published or JobAdvertisementStatus.Paused;

    private const string OfficeEditBlockedMessage = "الإعلان ده مينفعش يتعدّل من المكتب في حالته الحالية.";

    private async Task<string?> GetCategoryNameAsync(Guid? categoryId, CancellationToken ct)
    {
        if (!categoryId.HasValue) return null;
        var category = await uow.Repository<JobCategory>().FindAsync(c => c.Id == categoryId.Value, ct: ct);
        return category?.Name;
    }

    public async Task<ServiceResult<JobAdvertisementDto>> ApproveAsync(Guid officeId, Guid reviewerId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != JobAdvertisementStatus.UnderReview)
            return ServiceResult<JobAdvertisementDto>.Conflict("الإعلان ده مش تحت المراجعة دلوقتي.");
        // Confirmed 2026-11-23: the office must assign a real category before approving —
        // JobAdvertisement.CategoryId's doc comment.
        if (ad.CategoryId is null)
            return ServiceResult<JobAdvertisementDto>.Invalid("حدد تخصص للإعلان قبل ما توافق عليه.");

        // Confirmed 2026-11-30 (real behavior change, reported by the user): approval publishes the
        // ad immediately — job seekers can see and apply right away — instead of waiting for
        // payment. Payment only unlocks the employer's view of applicant contact info/CV
        // (ApplicantReviewService's own payment gate, untouched and still fully correct on its own,
        // independent of ad.Status). The employer already picked a package at creation time
        // (JobAdvertisement.JobAdvertisementPackageId), so duration/CV-limit are known now, not at
        // a later payment-confirm step — JobAdvertisementStatus.ApprovedAwaitingPayment is no
        // longer reached by this transition (kept in the enum for old data, never produced again).
        var package = await LoadPackageAsync(ad.JobAdvertisementPackageId, ct);
        if (package is null) return ServiceResult<JobAdvertisementDto>.Invalid("الإعلان ده مفيهوش باقة محددة.");

        ad.Status = JobAdvertisementStatus.Published;
        ad.ApprovedBy = reviewerId;
        ad.ApprovedAt = DateTime.UtcNow;
        ad.RejectionReason = null;
        // Confirmed 2026-12-03 (WORKFLOWS_AND_STATE_MACHINES.md §5): re-approving an edited live ad
        // must NOT restart its clock — only the first publication sets PublishedAt/ExpiresAt.
        // Resetting them here let an employer get unlimited free extensions by editing a typo.
        if (ad.PublishedAt is null)
        {
            ad.PublishedAt = DateTime.UtcNow;
            ad.ExpiresAt = ad.PublishedAt.Value.AddDays(ad.PackageDurationDays ?? package.DurationDays);
            // 2026-12-09: unpaid after 3 days → stopped (UnpaidJobAdvertisementService).
            ad.PaymentDueAt = ad.PublishedAt.Value.Add(UnpaidJobAdvertisements.PaymentWindow);
        }
        uow.Repository<JobAdvertisement>().Update(ad);

        // Confirmed 2026-12-01: the approval message tells the employer who to pay, when the
        // office has set one — EmploymentOffice.PaymentContactPhone's doc comment. Silently
        // omitted (no broken placeholder) for an office that hasn't set one yet.
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        var paymentContactSuffix = string.IsNullOrWhiteSpace(office?.PaymentContactPhone)
            ? string.Empty
            : $" من فضلك ادفع مستحقات الإعلان عن طريق التواصل مع {office.PaymentContactPhone}.";

        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct);
        var deadlineNote = !isPaid && ad.PaymentDueAt is { } due
            ? $" لازم السداد قبل {ArabicDateFormatter.FormatDateTime(due)}، وإلا الإعلان هيتوقف تلقائي ومش هيظهر للباحثين لحد ما تدفع."
            : string.Empty;
        await NotifyEmployerAsync(
            ad, "JobAdvertisement.Approved",
            $"إعلانك \"{ad.Title}\" اتنشر — الباحثين عن عمل يقدروا يقدّموا عليه دلوقتي. أكّد السداد عشان تقدر تشوف بيانات المتقدمين.{deadlineNote}{paymentContactSuffix}", ct);
        await NotifyMatchingJobSeekersAsync(ad, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> RejectAsync(Guid officeId, Guid reviewerId, Guid id, string reason, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != JobAdvertisementStatus.UnderReview)
            return ServiceResult<JobAdvertisementDto>.Conflict("الإعلان ده مش تحت المراجعة دلوقتي.");

        ad.Status = JobAdvertisementStatus.Rejected;
        ad.RejectionReason = reason.Trim();
        uow.Repository<JobAdvertisement>().Update(ad);

        // WORKFLOWS_AND_STATE_MACHINES.md §5 transition table: "Notification -> Employer".
        await NotifyEmployerAsync(ad, "JobAdvertisement.Rejected", $"إعلان \"{ad.Title}\" اترفض — السبب: {ad.RejectionReason}", ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    private async Task NotifyEmployerAsync(JobAdvertisement ad, string eventType, string message, CancellationToken ct)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == ad.EmployerId, ct: ct);
        if (employer is null) return;
        await notificationService.CreateAsync(ad.OfficeId, employer.UserId, eventType, message, nameof(JobAdvertisement), ad.Id, ct);
    }

    /// <summary>peppy-greeting-lighthouse.md's plan, item 4, tightened 2026-12-02: only this
    /// office's own approved, not-yet-employed seekers whose DesiredCategoryId matches exactly AND
    /// whose JobMatchCalculator percent reaches the threshold. Sent once per ad
    /// (MatchNotificationsSentAt) — a re-approval after an employer edit doesn't notify again.</summary>
    private async Task NotifyMatchingJobSeekersAsync(JobAdvertisement ad, CancellationToken ct)
    {
        if (ad.CategoryId is null || ad.MatchNotificationsSentAt is not null) return;

        var candidates = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
            a => a.OfficeId == ad.OfficeId && a.ReviewStatus == JobSeekerReviewStatus.Approved
                && (a.EmployedAt == null || a.LeftJobAt != null), ct: ct); // not currently employed (EmploymentStatus)

        var jobSeekerIds = candidates.Select(a => a.JobSeekerId).Distinct().ToList();
        var profiles = jobSeekerIds.Count == 0
            ? []
            : await uow.Repository<JobSeekerProfile>().ListAsync(
                p => jobSeekerIds.Contains(p.Id) && p.DesiredCategoryId == ad.CategoryId, ct: ct);

        if (profiles.Count > 0)
        {
            var profileIds = profiles.Select(p => p.Id).ToList();
            var languagesBySeeker = (await uow.Repository<JobSeekerLanguage>().ListAsync(
                    l => profileIds.Contains(l.JobSeekerId) && l.IsActive, ct: ct))
                .ToLookup(l => l.JobSeekerId);
            var experiencesBySeeker = (await uow.Repository<JobSeekerExperience>().ListAsync(
                    e => profileIds.Contains(e.JobSeekerId) && e.IsActive, ct: ct))
                .ToLookup(e => e.JobSeekerId);
            var adLanguages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);

            var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad.OfficeId, ct: ct);
            var officeName = office?.ArName ?? office?.Name ?? string.Empty;

            foreach (var profile in profiles)
            {
                var match = JobMatchCalculator.Calculate(
                    ad, adLanguages, profile, languagesBySeeker[profile.Id].ToList(), experiencesBySeeker[profile.Id].ToList());
                if (match.Percent < JobMatchCalculator.NotificationThresholdPercent) continue;

                await notificationService.CreateAsync(
                    ad.OfficeId, profile.UserId, "JobAdvertisement.NewInCategory",
                    $"في وظيفة جديدة مناسبة ليك بنسبة {match.Percent}%: \"{ad.Title}\" في {officeName}.",
                    nameof(JobAdvertisement), ad.Id, ct);
            }
        }

        ad.MatchNotificationsSentAt = DateTime.UtcNow;
    }

    public async Task<ServiceResult<JobAdvertisementDto>> PauseAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != JobAdvertisementStatus.Published)
            return ServiceResult<JobAdvertisementDto>.Conflict("الإيقاف بيكون بس للإعلان المنشور.");

        ad.Status = JobAdvertisementStatus.Paused;
        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> ResumeAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status == JobAdvertisementStatus.Paused && ad.ExpiresAt <= DateTime.UtcNow)
            return ServiceResult<JobAdvertisementDto>.Conflict("مدة الإعلان خلصت وهو موقوف — صاحب العمل يقدر يجدده.");
        if (ad.Status != JobAdvertisementStatus.Paused)
            return ServiceResult<JobAdvertisementDto>.Conflict("الاستئناف بيكون بس للإعلان الموقوف.");

        ad.Status = JobAdvertisementStatus.Published;
        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> ConfirmPaymentAsync(
        Guid officeId, Guid reviewerId, Guid id,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");
        // Confirmed 2026-12-03: approval publishes immediately and payment only unlocks applicant
        // data, so an employer paying after the ad ended (Expired/Closed), while it's Paused, or while
        // an edit is under review must still be recordable — otherwise applicants stayed locked forever.
        if (ad.PublishedAt is null)
            return ServiceResult<JobAdvertisementDto>.Conflict("تأكيد السداد بيكون بعد ما الإعلان يتنشر.");

        // Still a SELECT-then-INSERT race under concurrent requests on its own (confirmed
        // 2026-12-02) — AdvertisementPaymentConfiguration's unique index on JobAdvertisementId is
        // the DB-level backstop that actually prevents two Paid rows for the same ad.
        var existingPayment = await uow.Repository<AdvertisementPayment>().FindAsync(p => p.JobAdvertisementId == ad.Id, ct: ct);
        if (existingPayment is not null) return ServiceResult<JobAdvertisementDto>.Conflict("الإعلان ده اتدفع بالفعل.");

        // Confirmed 2026-11-30: no package choice here anymore — the employer already picked one at
        // creation (JobAdvertisement.JobAdvertisementPackageId), this just confirms payment against
        // it. IsActive isn't re-checked: the employer committed to it while it was active, the
        // office deactivating it later shouldn't block them getting what they already agreed to pay
        // for (same reasoning as the commercial-ads feature's own ConfirmPaymentAsync).
        var package = await LoadPackageAsync(ad.JobAdvertisementPackageId, ct);
        if (package is null) return ServiceResult<JobAdvertisementDto>.NotFound("الباقة دي مش موجودة.");

        if (!ReceiptAllowedMimeTypes.Contains(receiptContentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<JobAdvertisementDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (receiptFileSizeBytes <= 0 || receiptFileSizeBytes > maxSizeBytes)
            return ServiceResult<JobAdvertisementDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var receiptStorageKey = await fileStorage.SaveAsync(receiptContent, receiptFileName, receiptContentType, ct);

        // Deliberate v1 simplification (no payment gateway exists, no "initiate payment" route is
        // documented either): one manual office action records the payment AND publishes the ad,
        // collapsing the diagram's PaymentPending step rather than exposing an endpoint for a
        // transition nothing can ever trigger. WORKFLOWS_AND_STATE_MACHINES.md §5/§6.
        var payment = new AdvertisementPayment
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            EmployerId = ad.EmployerId,
            JobAdvertisementId = ad.Id,
            // The price this ad was created with — not the package's current one (2026-12-03).
            Amount = ad.PackagePrice ?? package.Price,
            Currency = ad.PackageCurrency ?? package.Currency,
            PaymentStatus = PaymentStatus.Paid,
            PaymentMethod = "Manual",
            PaidAt = DateTime.UtcNow,
            RecordedBy = reviewerId,
            ReceiptStorageKey = receiptStorageKey,
            ReceiptOriginalFileName = receiptFileName,
            ReceiptContentType = receiptContentType,
        };
        await uow.Repository<AdvertisementPayment>().AddAsync(payment, ct);

        // Confirmed 2026-12-03: the payment is committed FIRST. A request that loses the
        // concurrent-confirm race fails right here on the unique index — its stored receipt file is
        // deleted (no orphan) and it never reaches the notification below, which sends its email
        // inline, so the employer no longer gets a "payment confirmed" email from the losing request.
        await SavePaymentOrDiscardReceiptAsync(receiptStorageKey, ct);

        // Confirmed 2026-11-30: PublishedAt/ExpiresAt/CvViewLimit are NOT touched here — they were
        // already set at ApproveAsync (the ad has been live since approval). The payment unlocks the
        // employer's view of applicant contact info/CV (ApplicantReviewService's own payment gate),
        // and (2026-12-09) brings back an ad that was stopped for non-payment. The clock isn't
        // extended — same as a pause (WORKFLOWS §5), the package's days keep counting.
        ad.PaymentDueAt = null;
        var restarted = false;
        if (ad.Status == JobAdvertisementStatus.ApprovedAwaitingPayment && ad.StoppedForNonPaymentAt is not null)
        {
            ad.StoppedForNonPaymentAt = null;
            restarted = ad.ExpiresAt is null || ad.ExpiresAt > DateTime.UtcNow;
            ad.Status = restarted ? JobAdvertisementStatus.Published : JobAdvertisementStatus.Expired;
        }
        uow.Repository<JobAdvertisement>().Update(ad);

        await NotifyEmployerAsync(
            ad, "JobAdvertisement.Published",
            restarted
                ? $"المكتب أكّد سداد إعلانك \"{ad.Title}\" — رجع يتنشر للباحثين، وبيانات المتقدمين بقت متاحة لك دلوقتي."
                : $"المكتب أكّد سداد إعلانك \"{ad.Title}\" — بيانات المتقدمين بقت متاحة لك دلوقتي.",
            ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    private async Task SavePaymentOrDiscardReceiptAsync(string receiptStorageKey, CancellationToken ct)
    {
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(receiptStorageKey, CancellationToken.None);
            throw; // GlobalErrorHandlingMiddleware turns the unique-index violation into a 409
        }
    }

    private Task<JobAdvertisementPackage?> LoadPackageAsync(Guid? packageId, CancellationToken ct) =>
        packageId.HasValue
            ? uow.Repository<JobAdvertisementPackage>().FindAsync(p => p.Id == packageId.Value, ct: ct)
            : Task.FromResult<JobAdvertisementPackage?>(null);
}

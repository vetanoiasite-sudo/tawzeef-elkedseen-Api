using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobAdvertisements;

public class JobAdvertisementService(IUnitOfWork uow, INotificationService notificationService) : IJobAdvertisementService
{
    public async Task<ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>> ListActivePackagesAsync(CancellationToken ct = default)
    {
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>.Success([]);
        // The fixed 3 packages, created on first use for a brand-new office (OfficeDefaultPackages).
        if (await OfficeDefaultPackages.EnsureJobAdvertisementAsync(uow, office.Id, ct)) await uow.SaveChangesAsync(ct);

        var officeId = office.Id;
        var packages = await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == officeId && p.IsActive, ct: ct);
        return ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>.Success(
            packages.OrderBy(p => p.Level).Select(p => p.ToDto()).ToList());
    }

    public async Task<ServiceResult<PagedResult<JobAdvertisementListItemDto>>> ListMineAsync(
        Guid userId, JobAdvertisementQueryDto query, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<PagedResult<JobAdvertisementListItemDto>>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        var page = await uow.Repository<JobAdvertisement>().PageAsync(
            pageIndex,
            pageSize,
            a => a.EmployerId == employer.Id && (!query.Status.HasValue || a.Status == query.Status.Value),
            orderBy: a => a.CreationDate,
            descending: true,
            ct: ct);

        // Shown now that an employer may post through several offices (confirmed 2026-11-24) —
        // their own list no longer implies just one.
        var officeIds = page.Items.Select(a => a.OfficeId).Distinct().ToList();
        var officeNamesById = officeIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await uow.Repository<EmploymentOffice>().ListAsync(o => officeIds.Contains(o.Id), ct: ct))
                .ToDictionary(o => o.Id, o => o.ArName ?? o.Name);

        var categoryIds = page.Items.Where(a => a.CategoryId.HasValue).Select(a => a.CategoryId!.Value).Distinct().ToList();
        var categoryNamesById = categoryIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await uow.Repository<JobCategory>().ListAsync(c => categoryIds.Contains(c.Id), ct: ct))
                .ToDictionary(c => c.Id, c => c.Name);

        var packageIds = page.Items.Where(a => a.JobAdvertisementPackageId.HasValue).Select(a => a.JobAdvertisementPackageId!.Value).Distinct().ToList();
        var packagesById = packageIds.Count == 0
            ? new Dictionary<Guid, JobAdvertisementPackage>()
            : (await uow.Repository<JobAdvertisementPackage>().ListAsync(p => packageIds.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);

        return ServiceResult<PagedResult<JobAdvertisementListItemDto>>.Success(new PagedResult<JobAdvertisementListItemDto>
        {
            Items = page.Items.Select(a => a.ToListItemDto(
                categoryName: a.CategoryId.HasValue ? categoryNamesById.GetValueOrDefault(a.CategoryId.Value) : null,
                officeName: officeNamesById.GetValueOrDefault(a.OfficeId),
                package: a.JobAdvertisementPackageId.HasValue ? packagesById.GetValueOrDefault(a.JobAdvertisementPackageId.Value) : null)).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult<JobAdvertisementDto>> GetMineByIdAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<JobAdvertisementDto>.NotFound(error);

        var payment = await uow.Repository<AdvertisementPayment>().FindAsync(p => p.JobAdvertisementId == ad!.Id, ct: ct);
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad!.OfficeId, ct: ct);
        var categoryName = await GetCategoryNameAsync(ad!.CategoryId, ct);
        var package = await LoadPackageAsync(ad.JobAdvertisementPackageId, ct);
        var languages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);
        var dto = ad.ToDto(payment, categoryName: categoryName, officeName: office?.ArName ?? office?.Name,
            package: package, officePaymentContactPhone: office?.PaymentContactPhone, languages: languages);
        // 2026-12-08: which company account posted it (owner or a staff member).
        if (ad.CreatedBy is { } createdBy)
            dto.CreatedByName = (await uow.Repository<Domain.Identity.ApplicationUser>().FindAsync(u => u.Id == createdBy, ct: ct))?.FullName;
        return ServiceResult<JobAdvertisementDto>.Success(dto);
    }

    public async Task<ServiceResult<JobAdvertisementDto>> CreateAsync(Guid userId, CreateJobAdvertisementDto dto, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<JobAdvertisementDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        // El-Kedseen (2026-12-10): one office only — the ad always goes through it (TheOffice).
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<JobAdvertisementDto>.Invalid(TheOffice.UnavailableMessage);
        var officeId = office.Id;

        // Can't even start a draft ad until the company has applied to the office —
        // SubmitForReviewAsync still separately requires VerificationStatus.Approved before the ad
        // can go to its review queue; this is the earlier gate.
        var officeApplication = await uow.Repository<EmployerOfficeApplication>().FindAsync(
            a => a.EmployerId == employer.Id && a.OfficeId == officeId, ct: ct);
        if (officeApplication is null)
            return ServiceResult<JobAdvertisementDto>.Forbidden("أكمل ملف الشركة وابعته للمكتب الأول قبل ما تنزل إعلانات وظائف.");
        // Confirmed 2026-12-03 (WORKFLOWS §4 / TC-EMP-03): while the office has stopped cooperation,
        // creating ads there is denied outright — the employer used to find out only at submit.
        if (officeApplication.CooperationStatus != EmployerCooperationStatus.Active)
            return ServiceResult<JobAdvertisementDto>.Forbidden("المكتب موقف التعاون مع شركتك حاليًا، فمينفعش تنزل إعلانات.");

        var (requirements, requirementsError) = await JobAdvertisementRequirements.ValidateAsync(uow, dto, ct);
        if (requirementsError is not null) return ServiceResult<JobAdvertisementDto>.Invalid(requirementsError);

        // Confirmed 2026-11-30: the employer picks the package themselves at creation — not the
        // office at payment-confirm time (JobAdvertisement.JobAdvertisementPackageId's doc comment).
        var package = await uow.Repository<JobAdvertisementPackage>().FindAsync(
            p => p.Id == dto.JobAdvertisementPackageId && p.OfficeId == officeId, ct: ct);
        if (package is null) return ServiceResult<JobAdvertisementDto>.NotFound("الباقة غير موجودة.");
        if (!package.IsActive) return ServiceResult<JobAdvertisementDto>.Invalid("هذه الباقة متوقفة ولا يمكن استخدامها حاليًا.");

        var ad = new JobAdvertisement { Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id }.ApplyFrom(dto);
        ad.SnapshotPackage(package); // the price this ad keeps, whatever the office changes later
        await JobAdvertisementRequirements.ApplyAsync(uow, ad, dto, requirements!, ct);
        await uow.Repository<JobAdvertisement>().AddAsync(ad, ct);
        await uow.SaveChangesAsync(ct);

        var languages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);
        return ServiceResult<JobAdvertisementDto>.Success(
            ad.ToDto(categoryName: requirements!.Category.Name, package: package, languages: languages));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> UpdateAsync(Guid userId, Guid id, UpdateJobAdvertisementDto dto, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<JobAdvertisementDto>.NotFound(error);

        // API_DOCUMENTATION.md §3.6: edit is allowed on Draft, Rejected, or a live Published ad.
        if (ad!.Status is not (JobAdvertisementStatus.Draft or JobAdvertisementStatus.Rejected or JobAdvertisementStatus.Published))
            return ServiceResult<JobAdvertisementDto>.Conflict("الإعلان ده مينفعش يتعدّل في حالته الحالية.");

        var (requirements, requirementsError) = await JobAdvertisementRequirements.ValidateAsync(uow, dto, ct);
        if (requirementsError is not null) return ServiceResult<JobAdvertisementDto>.Invalid(requirementsError);

        // Confirmed 2026-12-03: the package can change only BEFORE the ad was ever published. Once
        // live, its duration and price are fixed (the payment is recorded against it) — changing
        // it afterwards let an employer pay for the cheap package, then switch to the unlimited-CV
        // one for free. A Draft/Rejected ad that was never published can still pick any package.
        var packageChanged = dto.JobAdvertisementPackageId != ad.JobAdvertisementPackageId;
        if (packageChanged && ad.PublishedAt is not null)
            return ServiceResult<JobAdvertisementDto>.Invalid("مينفعش تغيّر الباقة بعد ما الإعلان اتنشر.");

        var package = await uow.Repository<JobAdvertisementPackage>().FindAsync(
            p => p.Id == dto.JobAdvertisementPackageId && p.OfficeId == ad.OfficeId, ct: ct);
        if (package is null) return ServiceResult<JobAdvertisementDto>.NotFound("الباقة غير موجودة.");
        // An unchanged package stays usable even if the office deactivated it since.
        if (packageChanged && !package.IsActive)
            return ServiceResult<JobAdvertisementDto>.Invalid("هذه الباقة متوقفة ولا يمكن استخدامها حاليًا.");

        ad.ApplyFrom(dto);
        // A different package takes that package's CURRENT terms; keeping the same package keeps the
        // terms this ad was created with (2026-12-03). Pre-snapshot rows get filled on first edit.
        if (packageChanged || ad.PackagePrice is null) ad.SnapshotPackage(package);
        await JobAdvertisementRequirements.ApplyAsync(uow, ad, dto, requirements!, ct);

        // WORKFLOWS_AND_STATE_MACHINES.md §5: editing a live ad sends it back for re-approval
        // without touching PublishedAt/ExpiresAt; editing a Rejected ad clears the rejection and
        // returns it to Draft (the diagram's "Rejected -> Draft: Employer edits" edge) so the
        // normal Draft -> SubmittedForReview submit action applies next.
        if (ad.Status == JobAdvertisementStatus.Published)
        {
            ad.Status = JobAdvertisementStatus.UnderReview;
            await notificationService.CreateForOfficeMembersWithPermissionAsync(
                ad.OfficeId, ["jobadvertisements.approve"], "JobAdvertisement.ReSubmitted",
                $"تم تعديل إعلان منشور \"{ad.Title}\" — محتاج مراجعة تاني.", nameof(JobAdvertisement), ad.Id, ct);
        }
        else if (ad.Status == JobAdvertisementStatus.Rejected)
        {
            ad.Status = JobAdvertisementStatus.Draft;
            ad.RejectionReason = null;
        }

        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        var payment = await uow.Repository<AdvertisementPayment>().FindAsync(p => p.JobAdvertisementId == ad.Id, ct: ct);
        var languages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);
        return ServiceResult<JobAdvertisementDto>.Success(
            ad.ToDto(payment, categoryName: requirements!.Category.Name, package: package, languages: languages));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> SubmitForReviewAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<JobAdvertisementDto>.NotFound("مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.EmployerId == employer.Id, ct: ct);
        if (ad is null) return ServiceResult<JobAdvertisementDto>.NotFound("الإعلان ده مش موجود.");

        if (ad.Status != JobAdvertisementStatus.Draft)
            return ServiceResult<JobAdvertisementDto>.Conflict("التقديم للمراجعة بيكون بس للإعلان اللي لسه مسودة.");

        // WORKFLOWS_AND_STATE_MACHINES.md §5 transition table row 1 — checked against this specific
        // ad's own office (confirmed 2026-11-24: an employer may be Approved at one office and not
        // another), not a single employer-wide status.
        var officeApplication = await uow.Repository<EmployerOfficeApplication>().FindAsync(
            a => a.EmployerId == employer.Id && a.OfficeId == ad.OfficeId, ct: ct);
        if (officeApplication is null
            || officeApplication.VerificationStatus != EmployerVerificationStatus.Approved
            || officeApplication.CooperationStatus != EmployerCooperationStatus.Active)
            return ServiceResult<JobAdvertisementDto>.Forbidden("لازم شركتك تكون متوافق عليها والتعاون شغال قبل ما تنشر إعلانات.");

        ad.Status = JobAdvertisementStatus.SubmittedForReview;
        ad.SubmittedAt = DateTime.UtcNow;
        uow.Repository<JobAdvertisement>().Update(ad);

        await notificationService.CreateForOfficeMembersWithPermissionAsync(
            ad.OfficeId, ["jobadvertisements.approve"], "JobAdvertisement.Submitted",
            $"إعلان وظيفي جديد قُدّم للمراجعة: \"{ad.Title}\".", nameof(JobAdvertisement), ad.Id, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> CloseAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<JobAdvertisementDto>.NotFound(error);

        if (ad!.Status != JobAdvertisementStatus.Published)
            return ServiceResult<JobAdvertisementDto>.Conflict("الإغلاق بيكون بس للإعلان المنشور.");

        ad.Status = JobAdvertisementStatus.Closed;
        ad.ClosedAt = DateTime.UtcNow;
        uow.Repository<JobAdvertisement>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<JobAdvertisementDto>> RenewAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<JobAdvertisementDto>.NotFound(error);

        // WORKFLOWS_AND_STATE_MACHINES.md §5 confirmed item 17: renewal always creates a new row,
        // pre-filled from the expired one, never an update to it — a fresh payment follows the
        // normal submit -> approve -> payment flow on this new row.
        if (ad!.Status != JobAdvertisementStatus.Expired)
            return ServiceResult<JobAdvertisementDto>.Conflict("التجديد بيكون بس للإعلان المنتهي.");

        var renewed = new JobAdvertisement
        {
            Id = Guid.NewGuid(),
            OfficeId = ad.OfficeId,
            EmployerId = ad.EmployerId,
            Title = ad.Title,
            Description = ad.Description,
            Address = ad.Address,
            Governorate = ad.Governorate,
            City = ad.City,
            SalaryMin = ad.SalaryMin,
            VacancyCount = ad.VacancyCount,
            // Confirmed 2026-12-02: the category is the employer's own pick now, so it carries over
            // with every requirement field (and the language rows below) — this copy-list was a past bug.
            CategoryId = ad.CategoryId,
            RequiredJobTitle = ad.RequiredJobTitle,
            RequiredCareerLevel = ad.RequiredCareerLevel,
            RequiredDetailedCareerLevel = ad.RequiredDetailedCareerLevel,
            RequiredComputerSkills = ad.RequiredComputerSkills,
            RequiredEducationLevel = ad.RequiredEducationLevel,
            RequiredConscription = ad.RequiredConscription,
            RenewedFromAdvertisementId = ad.Id,
            // Confirmed 2026-11-30: carries over the same package the employer already picked —
            // they can change it via UpdateAsync before resubmitting if they want a different one.
            JobAdvertisementPackageId = ad.JobAdvertisementPackageId,
            CvViewLimit = ad.CvViewLimit,
        };
        // Every 2026-12-03 job term too (one shared copy so none is forgotten).
        JobAdvertisementTerms.CopyTo(ad, renewed);
        // A renewal is a new purchase — it takes the package's CURRENT price (2026-12-03).
        var renewalPackage = ad.JobAdvertisementPackageId is { } renewalPackageId
            ? await uow.Repository<JobAdvertisementPackage>().FindAsync(p => p.Id == renewalPackageId, ct: ct)
            : null;
        if (renewalPackage is not null) renewed.SnapshotPackage(renewalPackage);
        await uow.Repository<JobAdvertisement>().AddAsync(renewed, ct);

        var originalLanguages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);
        await JobAdvertisementRequirements.ReplaceLanguagesAsync(uow, renewed.Id,
            originalLanguages.Select(l => new JobAdvertisementLanguageRequirement
            {
                Id = Guid.NewGuid(),
                JobAdvertisementId = renewed.Id,
                LanguageCode = l.LanguageCode,
                MinLevel = l.MinLevel,
            }).ToList(), ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementDto>.Success(await BuildDtoAsync(renewed, ct));
    }

    private async Task<JobAdvertisementDto> BuildDtoAsync(JobAdvertisement ad, CancellationToken ct) =>
        ad.ToDto(
            categoryName: await GetCategoryNameAsync(ad.CategoryId, ct),
            package: await LoadPackageAsync(ad.JobAdvertisementPackageId, ct),
            languages: await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct));

    private async Task<(JobAdvertisement? Ad, string? Error)> LoadMineAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return (null, "مفيش حساب صاحب عمل مربوط بالمستخدم ده.");

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == id && a.EmployerId == employer.Id, ct: ct);
        return ad is null ? (null, "الإعلان ده مش موجود.") : (ad, null);
    }

    private async Task<string?> GetCategoryNameAsync(Guid? categoryId, CancellationToken ct)
    {
        if (!categoryId.HasValue) return null;
        var category = await uow.Repository<JobCategory>().FindAsync(c => c.Id == categoryId.Value, ct: ct);
        return category?.Name;
    }

    private Task<JobAdvertisementPackage?> LoadPackageAsync(Guid? packageId, CancellationToken ct) =>
        packageId.HasValue
            ? uow.Repository<JobAdvertisementPackage>().FindAsync(p => p.Id == packageId.Value, ct: ct)
            : Task.FromResult<JobAdvertisementPackage?>(null);
}

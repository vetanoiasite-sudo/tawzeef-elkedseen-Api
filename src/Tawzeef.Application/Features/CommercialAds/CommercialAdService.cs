using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.CommercialAdPackages;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.CommercialAds;

public class CommercialAdService(IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration, INotificationService notificationService) : ICommercialAdService
{
    private static readonly string[] ImageAllowedMimeTypes = ["image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<PagedResult<CommercialAdListItemDto>>> ListMineAsync(
        Guid userId, CommercialAdQueryDto query, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<PagedResult<CommercialAdListItemDto>>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        var page = await uow.Repository<CommercialAd>().PageAsync(
            pageIndex,
            pageSize,
            a => a.AdvertiserId == advertiser.Id && (!query.Status.HasValue || a.Status == query.Status.Value),
            orderBy: a => a.CreationDate,
            descending: true,
            ct: ct);

        var officeIds = page.Items.Select(a => a.OfficeId).Distinct().ToList();
        var officeNamesById = officeIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await uow.Repository<EmploymentOffice>().ListAsync(o => officeIds.Contains(o.Id), ct: ct))
                .ToDictionary(o => o.Id, o => o.ArName ?? o.Name);

        var packageIds = page.Items.Where(a => a.CommercialAdPackageId.HasValue).Select(a => a.CommercialAdPackageId!.Value).Distinct().ToList();
        var packagesById = packageIds.Count == 0
            ? new Dictionary<Guid, CommercialAdPackage>()
            : (await uow.Repository<CommercialAdPackage>().ListAsync(p => packageIds.Contains(p.Id), ct: ct))
                .ToDictionary(p => p.Id);

        return ServiceResult<PagedResult<CommercialAdListItemDto>>.Success(new PagedResult<CommercialAdListItemDto>
        {
            Items = page.Items.Select(a => a.ToListItemDto(
                officeName: officeNamesById.GetValueOrDefault(a.OfficeId),
                package: a.CommercialAdPackageId.HasValue ? packagesById.GetValueOrDefault(a.CommercialAdPackageId.Value) : null)).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult<CommercialAdDto>> GetMineByIdAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<CommercialAdDto>.NotFound(error);

        return ServiceResult<CommercialAdDto>.Success(await BuildDtoAsync(ad!, ct));
    }

    public async Task<ServiceResult<IReadOnlyList<CommercialAdPackageDto>>> ListActivePackagesAsync(CancellationToken ct = default)
    {
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<IReadOnlyList<CommercialAdPackageDto>>.Success([]);
        // The fixed 3 packages, created on first use for a brand-new office (OfficeDefaultPackages).
        if (await OfficeDefaultPackages.EnsureCommercialAsync(uow, office.Id, ct)) await uow.SaveChangesAsync(ct);

        var officeId = office.Id;
        var packages = await uow.Repository<CommercialAdPackage>().ListAsync(p => p.OfficeId == officeId && p.IsActive, ct: ct);
        return ServiceResult<IReadOnlyList<CommercialAdPackageDto>>.Success(
            packages.OrderBy(p => p.Level).Select(p => p.ToDto()).ToList());
    }

    private Task<CommercialAdPackage?> LoadPackageAsync(Guid? packageId, CancellationToken ct) =>
        packageId.HasValue
            ? uow.Repository<CommercialAdPackage>().FindAsync(p => p.Id == packageId.Value, ct: ct)
            : Task.FromResult<CommercialAdPackage?>(null);

    public async Task<ServiceResult<CommercialAdDto>> CreateAsync(
        Guid userId, CreateCommercialAdDto dto, Stream imageContent, string imageFileName, string imageContentType, long imageFileSizeBytes, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<CommercialAdDto>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        // El-Kedseen (2026-12-10): one office only — the ad always runs through it (TheOffice).
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<CommercialAdDto>.Invalid(TheOffice.UnavailableMessage);
        var officeId = office.Id;

        // An advertiser's row is created Approved at registration (AdvertiserOfficeApplication's doc
        // comment); one that somehow has none (the old "add an office" covered that) gets it here.
        var officeApplication = await uow.Repository<AdvertiserOfficeApplication>().FindAsync(
            a => a.AdvertiserId == advertiser.Id && a.OfficeId == officeId, ct: ct);
        if (officeApplication is null)
            await uow.Repository<AdvertiserOfficeApplication>().AddAsync(new AdvertiserOfficeApplication
            {
                Id = Guid.NewGuid(),
                AdvertiserId = advertiser.Id,
                OfficeId = officeId,
                VerificationStatus = AdvertiserVerificationStatus.Approved,
                ApprovedAt = DateTime.UtcNow,
            }, ct);
        else if (officeApplication.VerificationStatus != AdvertiserVerificationStatus.Approved)
            return ServiceResult<CommercialAdDto>.Forbidden("حسابك مش متوافق عليه من المكتب حاليًا، فمينفعش تنزل إعلانات تجارية.");

        var package = await uow.Repository<CommercialAdPackage>().FindAsync(
            p => p.Id == dto.CommercialAdPackageId && p.OfficeId == officeId, ct: ct);
        if (package is null) return ServiceResult<CommercialAdDto>.NotFound("الباقة دي مش موجودة.");
        if (!package.IsActive) return ServiceResult<CommercialAdDto>.Invalid("الباقة دي متوقفة ومينفعش تستخدمها دلوقتي.");

        if (!ImageAllowedMimeTypes.Contains(imageContentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<CommercialAdDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ JPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (imageFileSizeBytes <= 0 || imageFileSizeBytes > maxSizeBytes)
            return ServiceResult<CommercialAdDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        // 2026-12-15 (product owner): at least 800×250, read from the file itself — a tiny image
        // stretched over the ad slot showed as a dark box on the jobs page.
        var buffered = new MemoryStream();
        await imageContent.CopyToAsync(buffered, ct);
        buffered.Position = 0;
        var size = ImageDimensions.TryRead(buffered);
        if (size is null)
            return ServiceResult<CommercialAdDto>.Invalid("مش قادرين نقرا الصورة دي — ارفع صورة JPG أو PNG سليمة.");
        if (ImageDimensions.IsBelowAdMinimum(size.Value))
            return ServiceResult<CommercialAdDto>.Invalid(ImageDimensions.AdTooSmallMessage(size.Value.Width, size.Value.Height));
        buffered.Position = 0;

        var storageKey = await fileStorage.SaveAsync(buffered, imageFileName, imageContentType, ct);

        var ad = new CommercialAd
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            AdvertiserId = advertiser.Id,
            ImageStorageKey = storageKey,
            ImageOriginalFileName = imageFileName,
            ImageContentType = imageContentType,
        }.ApplyFrom(dto);
        ad.SnapshotPackage(package); // the price this ad keeps, whatever the office changes later
        await uow.Repository<CommercialAd>().AddAsync(ad, ct);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            // Never leave an orphaned creative on disk when the row didn't make it (2026-12-03).
            await fileStorage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }

        return ServiceResult<CommercialAdDto>.Success(await BuildDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> UpdateAsync(Guid userId, Guid id, UpdateCommercialAdDto dto, CancellationToken ct = default)
    {
        var (ad, error) = await LoadMineAsync(userId, id, ct);
        if (error is not null) return ServiceResult<CommercialAdDto>.NotFound(error);

        if (ad!.Status is not (CommercialAdStatus.Draft or CommercialAdStatus.Rejected))
            return ServiceResult<CommercialAdDto>.Conflict("الإعلان ده مينفعش يتعدّل في حالته الحالية.");

        var package = await uow.Repository<CommercialAdPackage>().FindAsync(
            p => p.Id == dto.CommercialAdPackageId && p.OfficeId == ad.OfficeId, ct: ct);
        if (package is null) return ServiceResult<CommercialAdDto>.NotFound("الباقة دي مش موجودة.");
        if (!package.IsActive) return ServiceResult<CommercialAdDto>.Invalid("الباقة دي متوقفة ومينفعش تستخدمها دلوقتي.");

        var packageChanged = ad.CommercialAdPackageId != dto.CommercialAdPackageId;
        ad.ApplyFrom(dto);
        // Switching package takes its CURRENT terms; the same package keeps the original ones.
        if (packageChanged || ad.PackagePrice is null) ad.SnapshotPackage(package);
        if (ad.Status == CommercialAdStatus.Rejected)
        {
            ad.Status = CommercialAdStatus.Draft;
            ad.RejectionReason = null;
        }

        uow.Repository<CommercialAd>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> SubmitForReviewAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<CommercialAdDto>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.AdvertiserId == advertiser.Id, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");

        if (ad.Status != CommercialAdStatus.Draft)
            return ServiceResult<CommercialAdDto>.Conflict("التقديم للمراجعة بيكون بس للإعلان اللي لسه مسودة.");

        ad.Status = CommercialAdStatus.SubmittedForReview;
        ad.SubmittedAt = DateTime.UtcNow;
        uow.Repository<CommercialAd>().Update(ad);

        await notificationService.CreateForOfficeMembersWithPermissionAsync(
            ad.OfficeId, ["commercialads.approve"], "CommercialAd.Submitted", $"إعلان تجاري جديد اتبعت للمراجعة: \"{ad.Title}\".", nameof(CommercialAd), ad.Id, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<List<PublicCommercialAdDto>>> ListPublicAsync(CommercialAdPlacement placement, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var ads = await uow.Repository<CommercialAd>().ListAsync(
            a => a.Status == CommercialAdStatus.Published && a.ExpiresAt != null && a.ExpiresAt > now, ct: ct);

        return ServiceResult<List<PublicCommercialAdDto>>.Success(
            ads.Where(a => CommercialAdPlacementRules.LevelCoversPlacement(a.PlacementLevel ?? 0, placement))
                .OrderByDescending(a => a.PublishedAt)
                .Select(a => a.ToPublicDto())
                .ToList());
    }

    /// <summary>Anonymous: only what ListPublicAsync would show — Published and not yet expired
    /// (audit 🟡 2026-12-03; it used to serve any ad's image to anyone with the link).</summary>
    public async Task<CommercialAdImageFileDto?> GetImageFileAsync(Guid id, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var ad = await uow.Repository<CommercialAd>().FindAsync(
            a => a.Id == id && a.Status == CommercialAdStatus.Published && a.ExpiresAt != null && a.ExpiresAt > now, ct: ct);
        return ad is null ? null : await OpenImageAsync(ad, ct);
    }

    /// <summary>The advertiser's own ad, in any status.</summary>
    public async Task<CommercialAdImageFileDto?> GetMyImageFileAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return null;
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.AdvertiserId == advertiser.Id, ct: ct);
        return ad is null ? null : await OpenImageAsync(ad, ct);
    }

    internal static async Task<CommercialAdImageFileDto> OpenImageAsync(CommercialAd ad, IFileStorage fileStorage, CancellationToken ct)
    {
        var content = await fileStorage.OpenReadAsync(ad.ImageStorageKey, ct);
        return new CommercialAdImageFileDto
        {
            Content = content,
            FileName = ad.ImageOriginalFileName,
            ContentType = ad.ImageContentType,
        };
    }

    private Task<CommercialAdImageFileDto> OpenImageAsync(CommercialAd ad, CancellationToken ct) => OpenImageAsync(ad, fileStorage, ct);

    /// <summary>The one full advertiser-side view of an ad (2026-12-15 E2E): get, create, edit and
    /// submit all answer with it, so the office name and payment don't vanish after an action.</summary>
    private async Task<CommercialAdDto> BuildDtoAsync(CommercialAd ad, CancellationToken ct)
    {
        var payment = await uow.Repository<CommercialAdPayment>().FindAsync(p => p.CommercialAdId == ad.Id, ct: ct);
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad.OfficeId, ct: ct);
        var package = await LoadPackageAsync(ad.CommercialAdPackageId, ct);
        var dto = ad.ToDto(payment, officeName: office?.ArName ?? office?.Name, package: package,
            officePaymentContactPhone: office?.PaymentContactPhone);
        dto.OfficePhone = office?.Phone;
        // 2026-12-16: the advertiser sees the money the office gave back, not just "paid" on a closed ad.
        if (dto.Payment is not null && payment is not null)
            dto.Payment.Refund = await PayerRefunds.LoadAsync(uow, AdvertisementKind.Commercial, payment.Id, ct);
        return dto;
    }

    private async Task<(CommercialAd? Ad, string? Error)> LoadMineAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return (null, "مفيش حساب معلن مربوط بالمستخدم ده.");

        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.AdvertiserId == advertiser.Id, ct: ct);
        return ad is null ? (null, "الإعلان ده مش موجود.") : (ad, null);
    }
}

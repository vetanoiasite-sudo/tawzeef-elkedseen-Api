using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.CommercialAds;

public class CommercialAdReviewService(
    IUnitOfWork uow, INotificationService notificationService, IFileStorage fileStorage, IConfiguration configuration,
    IAdvertisementRefundService refundService) : ICommercialAdReviewService
{
    private static readonly string[] ReceiptAllowedMimeTypes = ["application/pdf", "image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<PagedResult<CommercialAdListItemDto>>> ListQueueAsync(
        Guid officeId, CommercialAdQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        // Search: the ad's title, or the advertiser's name / email / mobile.
        var search = OfficeListSearch.Clean(query.Search);
        var searchAdvertiserIds = new List<Guid>();
        if (search != null)
        {
            var userIds = await OfficeListSearch.MatchingUserIdsAsync(uow, search, ct);
            searchAdvertiserIds = (await uow.Repository<Advertiser>().ListAsync(
                    a => a.DisplayName.Contains(search)
                        || (a.RepresentativeName != null && a.RepresentativeName.Contains(search))
                        || (a.CompanyEmail != null && a.CompanyEmail.Contains(search))
                        || userIds.Contains(a.UserId),
                    ct: ct))
                .Select(a => a.Id).ToList();
        }

        var page = await uow.Repository<CommercialAd>().PageAsync(
            pageIndex,
            pageSize,
            a => a.OfficeId == officeId && (!query.Status.HasValue || a.Status == query.Status.Value)
                && (search == null || a.Title.Contains(search) || searchAdvertiserIds.Contains(a.AdvertiserId)),
            orderBy: a => a.CreationDate,
            descending: true,
            ct: ct);

        var advertiserIds = page.Items.Select(a => a.AdvertiserId).Distinct().ToList();
        var advertisers = advertiserIds.Count == 0
            ? []
            : await uow.Repository<Advertiser>().ListAsync(a => advertiserIds.Contains(a.Id), ct: ct);
        var namesByAdvertiser = advertisers.ToDictionary(a => a.Id, a => a.DisplayName);

        var packageIds = page.Items.Where(a => a.CommercialAdPackageId.HasValue).Select(a => a.CommercialAdPackageId!.Value).Distinct().ToList();
        var packagesById = packageIds.Count == 0
            ? new Dictionary<Guid, CommercialAdPackage>()
            : (await uow.Repository<CommercialAdPackage>().ListAsync(p => packageIds.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);

        var pageAdIds = page.Items.Select(a => a.Id).ToList();
        var paidByAd = pageAdIds.Count == 0
            ? []
            : (await uow.Repository<CommercialAdPayment>().ListAsync(
                p => pageAdIds.Contains(p.CommercialAdId) && p.PaymentStatus == PaymentStatus.Paid, ct: ct))
                .ToDictionary(p => p.CommercialAdId);
        var refundedIds = await refundService.LoadRefundedAdIdsAsync(AdvertisementKind.Commercial, pageAdIds, ct);

        return ServiceResult<PagedResult<CommercialAdListItemDto>>.Success(new PagedResult<CommercialAdListItemDto>
        {
            Items = page.Items.Select(a =>
            {
                var item = a.ToListItemDto(
                    namesByAdvertiser.GetValueOrDefault(a.AdvertiserId),
                    package: a.CommercialAdPackageId.HasValue ? packagesById.GetValueOrDefault(a.CommercialAdPackageId.Value) : null);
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

    public async Task<ServiceResult<CommercialAdDto>> GetByIdAsync(Guid officeId, Guid id, CancellationToken ct = default, bool startReview = true)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");

        // Same implicit-transition convention as JobAdvertisementReviewService.GetByIdAsync.
        if (startReview && ad.Status == CommercialAdStatus.SubmittedForReview)
        {
            ad.Status = CommercialAdStatus.UnderReview;
            uow.Repository<CommercialAd>().Update(ad);
            await uow.SaveChangesAsync(ct);
        }

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    /// <summary>The full office detail shape — advertiser, payment (+ its refund) and package —
    /// returned by every office action, so a paid ad's payment/refund never drops out of the
    /// response after approve/pause/resume (2026-12-08).</summary>
    private async Task<CommercialAdDto> BuildDetailDtoAsync(CommercialAd ad, CancellationToken ct)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.Id == ad.AdvertiserId, ct: ct);
        var payment = await uow.Repository<CommercialAdPayment>().FindAsync(p => p.CommercialAdId == ad.Id, ct: ct);
        var package = await LoadPackageAsync(ad.CommercialAdPackageId, ct);
        var dto = ad.ToDto(payment, advertiserDisplayName: advertiser?.DisplayName, package: package, forOffice: true);
        if (dto.Payment is not null && payment is not null)
            dto.Payment.Refund = (await refundService.LoadForPaymentsAsync(AdvertisementKind.Commercial, [payment.Id], ct)).GetValueOrDefault(payment.Id);
        await AddImageSizeAsync(dto, ad, ct);
        return dto;
    }

    /// <summary>2026-12-15: the reviewer is warned about an image under the 800×250 minimum
    /// (ImageDimensions) — the upload refuses those now, but older ads may still have one.</summary>
    private async Task AddImageSizeAsync(CommercialAdDto dto, CommercialAd ad, CancellationToken ct)
    {
        try
        {
            await using var stream = await fileStorage.OpenReadAsync(ad.ImageStorageKey, ct);
            var size = ImageDimensions.TryRead(stream);
            if (size is null) return;
            dto.ImageWidth = size.Value.Width;
            dto.ImageHeight = size.Value.Height;
            dto.ImageTooSmall = ImageDimensions.IsBelowAdMinimum(size.Value);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // A missing file must not break the review page; it simply shows no size.
        }
    }

    public async Task<ServiceResult<CommercialAdDto>> ApproveAsync(Guid officeId, Guid reviewerId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != CommercialAdStatus.UnderReview)
            return ServiceResult<CommercialAdDto>.Conflict("الإعلان ده مش تحت المراجعة دلوقتي.");

        ad.Status = CommercialAdStatus.ApprovedAwaitingPayment;
        ad.ApprovedBy = reviewerId;
        ad.ApprovedAt = DateTime.UtcNow;
        ad.RejectionReason = null;
        uow.Repository<CommercialAd>().Update(ad);

        // Confirmed 2026-12-01: the approval message tells the advertiser who to pay, when the
        // office has set one — EmploymentOffice.PaymentContactPhone's doc comment. Silently
        // omitted (no broken placeholder) for an office that hasn't set one yet.
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        var paymentContactSuffix = string.IsNullOrWhiteSpace(office?.PaymentContactPhone)
            ? string.Empty
            : $" من فضلك ادفع مستحقات الإعلان عن طريق التواصل مع {office.PaymentContactPhone}.";

        await NotifyAdvertiserAsync(
            ad, "CommercialAd.Approved",
            $"إعلانك التجاري \"{ad.Title}\" اتوافق عليه — كمّل السداد عشان يتنشر.{paymentContactSuffix}", ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> RejectAsync(Guid officeId, Guid reviewerId, Guid id, string reason, CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != CommercialAdStatus.UnderReview)
            return ServiceResult<CommercialAdDto>.Conflict("الإعلان ده مش تحت المراجعة دلوقتي.");

        ad.Status = CommercialAdStatus.Rejected;
        ad.RejectionReason = reason.Trim();
        uow.Repository<CommercialAd>().Update(ad);

        await NotifyAdvertiserAsync(ad, "CommercialAd.Rejected", $"إعلانك التجاري \"{ad.Title}\" اترفض — السبب: {ad.RejectionReason}", ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> PauseAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != CommercialAdStatus.Published)
            return ServiceResult<CommercialAdDto>.Conflict("الإيقاف بيكون بس للإعلان المنشور.");

        ad.Status = CommercialAdStatus.Paused;
        uow.Repository<CommercialAd>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> ResumeAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status == CommercialAdStatus.Paused && ad.ExpiresAt <= DateTime.UtcNow)
            return ServiceResult<CommercialAdDto>.Conflict("مدة الإعلان خلصت وهو موقوف.");
        if (ad.Status != CommercialAdStatus.Paused)
            return ServiceResult<CommercialAdDto>.Conflict("الاستئناف بيكون بس للإعلان الموقوف.");

        ad.Status = CommercialAdStatus.Published;
        uow.Repository<CommercialAd>().Update(ad);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    public async Task<ServiceResult<CommercialAdDto>> ConfirmPaymentAsync(
        Guid officeId, Guid reviewerId, Guid id,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<CommercialAdDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status != CommercialAdStatus.ApprovedAwaitingPayment)
            return ServiceResult<CommercialAdDto>.Conflict("الإعلان ده مش في انتظار تأكيد السداد.");

        // Confirmed 2026-12-02: this was missing entirely (unlike JobAdvertisementReviewService's
        // own ConfirmPaymentAsync) — a double-click or retry could record two Paid rows for the
        // same ad. Still a SELECT-then-INSERT race under concurrent requests on its own;
        // CommercialAdPaymentConfiguration's unique index on CommercialAdId is the DB-level
        // backstop for that.
        var existingPayment = await uow.Repository<CommercialAdPayment>().FindAsync(p => p.CommercialAdId == ad.Id, ct: ct);
        if (existingPayment is not null) return ServiceResult<CommercialAdDto>.Conflict("الإعلان ده اتدفع بالفعل.");

        // Confirmed 2026-11-30: the advertiser already picked this package when creating the ad
        // (CommercialAd.CommercialAdPackageId's doc comment) — this just confirms payment against
        // it, no package choice here anymore. IsActive isn't re-checked: the advertiser committed
        // to it while it was active, the office deactivating it later shouldn't block them getting
        // what they already agreed to pay for.
        var package = await LoadPackageAsync(ad.CommercialAdPackageId, ct);
        if (package is null) return ServiceResult<CommercialAdDto>.NotFound("الباقة دي مش موجودة.");

        if (!ReceiptAllowedMimeTypes.Contains(receiptContentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<CommercialAdDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (receiptFileSizeBytes <= 0 || receiptFileSizeBytes > maxSizeBytes)
            return ServiceResult<CommercialAdDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var receiptStorageKey = await fileStorage.SaveAsync(receiptContent, receiptFileName, receiptContentType, ct);

        // Same v1 simplification as JobAdvertisementReviewService.ConfirmPaymentAsync: one manual
        // office action records the payment AND publishes the ad.
        var payment = new CommercialAdPayment
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            AdvertiserId = ad.AdvertiserId,
            CommercialAdId = ad.Id,
            // The terms this ad was created with — not the package's current ones (2026-12-03).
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
        await uow.Repository<CommercialAdPayment>().AddAsync(payment, ct);

        ad.Status = CommercialAdStatus.Published;
        ad.PublishedAt = DateTime.UtcNow;
        ad.ExpiresAt = ad.PublishedAt.Value.AddDays(ad.PackageDurationDays ?? package.DurationDays);
        ad.PlacementLevel = ad.PackageLevel ?? package.Level;
        uow.Repository<CommercialAd>().Update(ad);

        // Confirmed 2026-12-03: commit the payment + publish FIRST — the losing request of a
        // concurrent confirm fails here on the unique index, its receipt file is deleted, and it
        // never sends the advertiser the (inline-email) "published" notification below.
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(receiptStorageKey, CancellationToken.None);
            throw; // GlobalErrorHandlingMiddleware turns the unique-index violation into a 409
        }

        await NotifyAdvertiserAsync(ad, "CommercialAd.Published", $"إعلانك التجاري \"{ad.Title}\" اتنشر.", ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdDto>.Success(await BuildDetailDtoAsync(ad, ct));
    }

    private Task<CommercialAdPackage?> LoadPackageAsync(Guid? packageId, CancellationToken ct) =>
        packageId.HasValue
            ? uow.Repository<CommercialAdPackage>().FindAsync(p => p.Id == packageId.Value, ct: ct)
            : Task.FromResult<CommercialAdPackage?>(null);

    /// <summary>This office's ad image, in any status (audit 🟡 2026-12-03 — the public link now
    /// serves Published ads only).</summary>
    public async Task<CommercialAdImageFileDto?> GetImageAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == id && a.OfficeId == officeId, ct: ct);
        return ad is null ? null : await CommercialAdService.OpenImageAsync(ad, fileStorage, ct);
    }

    public async Task<ServiceResult<CommercialAdReceiptFileDto>> GetReceiptAsync(Guid officeId, Guid paymentId, CancellationToken ct = default)
    {
        var payment = await uow.Repository<CommercialAdPayment>().FindAsync(p => p.Id == paymentId && p.OfficeId == officeId, ct: ct);
        if (payment is null) return ServiceResult<CommercialAdReceiptFileDto>.NotFound("الدفعة دي مش موجودة.");

        var content = await fileStorage.OpenReadAsync(payment.ReceiptStorageKey, ct);
        return ServiceResult<CommercialAdReceiptFileDto>.Success(new CommercialAdReceiptFileDto
        {
            Content = content,
            FileName = payment.ReceiptOriginalFileName,
            ContentType = payment.ReceiptContentType,
        });
    }

    private async Task NotifyAdvertiserAsync(CommercialAd ad, string eventType, string message, CancellationToken ct)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.Id == ad.AdvertiserId, ct: ct);
        if (advertiser is null) return;
        await notificationService.CreateAsync(ad.OfficeId, advertiser.UserId, eventType, message, nameof(CommercialAd), ad.Id, ct);
    }
}

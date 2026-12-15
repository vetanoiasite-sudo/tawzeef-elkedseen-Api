using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.CvTopUps;

/// <summary>
/// Confirmed 2026-12-09 (product owner): on a paid, live ad the company can see more CVs by
/// upgrading to a higher package of the same office (pays the price difference; gets that
/// package's CV limit and the extra days) or by buying extra CVs at the office's per-CV price.
/// One request waits at a time; the office confirms it with the receipt (the ad changes only then)
/// or rejects it with a reason. The ad's own package/price fields are left as bought — the upgrade
/// lives in its JobAdvertisementCvTopUp row, so the original payment never reads as "old price".
/// </summary>
public class CvTopUpService(
    IUnitOfWork uow, IFileStorage fileStorage, INotificationService notifications, IConfiguration configuration) : ICvTopUpService
{
    private static readonly string[] ReceiptAllowedMimeTypes = ["application/pdf", "image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;
    private static readonly string[] OfficePaymentPermissions = ["advertisementpayments.record"];

    // ── Company ────────────────────────────────────────────────────────────────────────────────

    public async Task<ServiceResult<CvTopUpOptionsDto>> GetForEmployerAsync(Guid userId, Guid adId, CancellationToken ct = default)
    {
        var (employer, ad) = await LoadOwnedAsync(userId, adId, ct);
        if (ad is null) return ServiceResult<CvTopUpOptionsDto>.NotFound("الإعلان ده مش موجود.");

        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad.OfficeId, ct: ct);
        var topUps = await uow.Repository<JobAdvertisementCvTopUp>().ListAsync(t => t.JobAdvertisementId == ad.Id, ct: ct);
        var dtos = await ToDtosAsync(topUps, forOffice: false, ct);
        var pending = dtos.FirstOrDefault(t => t.Status == nameof(CvTopUpStatus.Pending));

        var result = new CvTopUpOptionsDto
        {
            CvViewLimit = ad.CvViewLimit,
            CvViewsUsed = ad.CvViewsUsed,
            ExtraCvPrice = office?.ExtraCvPrice,
            OfficePaymentContactPhone = office?.PaymentContactPhone,
            Pending = pending,
            History = dtos.Where(t => t.Status != nameof(CvTopUpStatus.Pending)).ToList(),
        };

        var blocker = await BlockerAsync(ad, pending is not null, ct);
        if (blocker is not null)
        {
            result.Reason = blocker;
            return ServiceResult<CvTopUpOptionsDto>.Success(result);
        }

        result.Upgrades = await UpgradeOptionsAsync(ad, topUps, ct);
        result.CanRequest = result.Upgrades.Count > 0 || result.ExtraCvPrice is not null;
        if (!result.CanRequest) result.Reason = "المكتب مش بيبيع CVs زيادة دلوقتي، ومفيش باقة أعلى من باقتك.";
        return ServiceResult<CvTopUpOptionsDto>.Success(result);
    }

    public async Task<ServiceResult<CvTopUpDto>> RequestAsync(Guid userId, Guid adId, RequestCvTopUpDto dto, CancellationToken ct = default)
    {
        var (employer, ad) = await LoadOwnedAsync(userId, adId, ct);
        if (ad is null || employer is null) return ServiceResult<CvTopUpDto>.NotFound("الإعلان ده مش موجود.");

        var hasPending = await uow.Repository<JobAdvertisementCvTopUp>().AnyAsync(
            t => t.JobAdvertisementId == ad.Id && t.Status == CvTopUpStatus.Pending, ct);
        var blocker = await BlockerAsync(ad, hasPending, ct);
        if (blocker is not null) return ServiceResult<CvTopUpDto>.Conflict(blocker);

        var topUp = new JobAdvertisementCvTopUp
        {
            Id = Guid.NewGuid(),
            OfficeId = ad.OfficeId,
            EmployerId = employer.Id,
            JobAdvertisementId = ad.Id,
            RequestedBy = userId,
            CreatedBy = userId,
        };

        string what;
        if (dto.Kind == nameof(CvTopUpKind.PackageUpgrade))
        {
            var topUps = await uow.Repository<JobAdvertisementCvTopUp>().ListAsync(t => t.JobAdvertisementId == ad.Id, ct: ct);
            var option = (await UpgradeOptionsAsync(ad, topUps, ct)).FirstOrDefault(o => o.PackageId == dto.ToPackageId);
            if (option is null) return ServiceResult<CvTopUpDto>.Invalid("الباقة دي مش متاحة للترقية.");

            topUp.Kind = CvTopUpKind.PackageUpgrade;
            topUp.ToPackageId = option.PackageId;
            topUp.ToPackageName = option.Name;
            topUp.ExtraDays = option.ExtraDays;
            topUp.Amount = option.Amount;
            topUp.Currency = option.Currency;
            what = $"ترقية إعلان \"{ad.Title}\" إلى {option.Name}";
        }
        else if (dto.Kind == nameof(CvTopUpKind.ExtraCvs))
        {
            var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == ad.OfficeId, ct: ct);
            if (office?.ExtraCvPrice is not { } price) return ServiceResult<CvTopUpDto>.Invalid("المكتب مش بيبيع CVs زيادة دلوقتي.");
            if (dto.ExtraCvCount is not { } count || count < 1) return ServiceResult<CvTopUpDto>.Invalid("اكتب عدد الـ CVs اللي عايزها.");

            topUp.Kind = CvTopUpKind.ExtraCvs;
            topUp.ExtraCvCount = count;
            topUp.Amount = price * count;
            what = $"{count} CV زيادة لإعلان \"{ad.Title}\"";
        }
        else
        {
            return ServiceResult<CvTopUpDto>.Invalid("اختار نوع الزيادة.");
        }

        await uow.Repository<JobAdvertisementCvTopUp>().AddAsync(topUp, ct);
        await EmployerAccounts.LogAsync(uow, employer.Id, userId, $"طلب {what}", nameof(JobAdvertisement), ad.Id, ct);
        await notifications.CreateForOfficeMembersWithPermissionAsync(
            ad.OfficeId, OfficePaymentPermissions, "JobAdvertisement.CvTopUpRequested",
            $"شركة {employer.DisplayName} طلبت {what} — المبلغ {Money(topUp.Amount)} {CurrencyName(topUp.Currency)}. أكّد السداد من صفحة الإعلان أول ما يوصلك.",
            nameof(JobAdvertisement), ad.Id, ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<CvTopUpDto>.Success((await ToDtosAsync([topUp], forOffice: false, ct))[0]);
    }

    public async Task<ServiceResult> CancelAsync(Guid userId, Guid topUpId, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult.NotFound("الطلب ده مش موجود.");
        var topUp = await uow.Repository<JobAdvertisementCvTopUp>().FindAsync(t => t.Id == topUpId && t.EmployerId == employer.Id, ct: ct);
        if (topUp is null) return ServiceResult.NotFound("الطلب ده مش موجود.");
        if (topUp.Status != CvTopUpStatus.Pending) return ServiceResult.Conflict("الطلب ده مبقاش مستني — مينفعش يتلغي.");

        topUp.Status = CvTopUpStatus.Cancelled;
        topUp.DecidedAt = DateTime.UtcNow;
        topUp.DecidedBy = userId;
        uow.Repository<JobAdvertisementCvTopUp>().Update(topUp);
        await EmployerAccounts.LogAsync(uow, employer.Id, userId, "لغى طلب زيادة CVs", nameof(JobAdvertisement), topUp.JobAdvertisementId, ct);
        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    // ── Office ─────────────────────────────────────────────────────────────────────────────────

    public async Task<ServiceResult<IReadOnlyList<CvTopUpDto>>> ListForOfficeAsync(Guid officeId, Guid adId, CancellationToken ct = default)
    {
        var exists = await uow.Repository<JobAdvertisement>().AnyAsync(a => a.Id == adId && a.OfficeId == officeId, ct);
        if (!exists) return ServiceResult<IReadOnlyList<CvTopUpDto>>.NotFound("الإعلان ده مش موجود.");
        var topUps = await uow.Repository<JobAdvertisementCvTopUp>().ListAsync(t => t.JobAdvertisementId == adId && t.OfficeId == officeId, ct: ct);
        return ServiceResult<IReadOnlyList<CvTopUpDto>>.Success(await ToDtosAsync(topUps, forOffice: true, ct));
    }

    public async Task<ServiceResult<CvTopUpDto>> ConfirmAsync(
        Guid officeId, Guid reviewerId, Guid topUpId,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default)
    {
        var topUp = await uow.Repository<JobAdvertisementCvTopUp>().FindAsync(t => t.Id == topUpId && t.OfficeId == officeId, ct: ct);
        if (topUp is null) return ServiceResult<CvTopUpDto>.NotFound("الطلب ده مش موجود.");
        if (topUp.Status != CvTopUpStatus.Pending) return ServiceResult<CvTopUpDto>.Conflict("الطلب ده مبقاش مستني تأكيد.");

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == topUp.JobAdvertisementId, ct: ct);
        if (ad is null) return ServiceResult<CvTopUpDto>.NotFound("الإعلان ده مش موجود.");
        if (ad.Status is JobAdvertisementStatus.Closed or JobAdvertisementStatus.Cancelled)
            return ServiceResult<CvTopUpDto>.Conflict("الإعلان ده اتقفل — ارفض الطلب بدل ما تأكده.");

        if (!ReceiptAllowedMimeTypes.Contains(receiptContentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<CvTopUpDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");
        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (receiptFileSizeBytes <= 0 || receiptFileSizeBytes > maxSizeBytes)
            return ServiceResult<CvTopUpDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        JobAdvertisementPackage? package = null;
        if (topUp.Kind == CvTopUpKind.PackageUpgrade)
        {
            package = topUp.ToPackageId is { } pid
                ? await uow.Repository<JobAdvertisementPackage>().FindAsync(p => p.Id == pid, ct: ct)
                : null;
            if (package is null) return ServiceResult<CvTopUpDto>.Conflict("الباقة اللي في الطلب مبقتش موجودة — ارفض الطلب.");
        }

        var now = DateTime.UtcNow;
        topUp.ReceiptStorageKey = await fileStorage.SaveAsync(receiptContent, receiptFileName, receiptContentType, ct);
        topUp.ReceiptOriginalFileName = receiptFileName;
        topUp.ReceiptContentType = receiptContentType;
        topUp.Status = CvTopUpStatus.Paid;
        topUp.PaidAt = now;
        topUp.RecordedBy = reviewerId;
        topUp.DecidedAt = now;
        topUp.DecidedBy = reviewerId;
        topUp.CvViewLimitBefore = ad.CvViewLimit;

        if (package is not null)
        {
            ad.CvViewLimit = package.CvViewLimit is null ? null : Math.Max(package.CvViewLimit.Value, ad.CvViewLimit ?? 0);
            if (topUp.ExtraDays > 0 && ad.ExpiresAt is { } expires) ad.ExpiresAt = expires.AddDays(topUp.ExtraDays);
        }
        else if (ad.CvViewLimit is { } limit)
        {
            ad.CvViewLimit = limit + (topUp.ExtraCvCount ?? 0);
        }
        topUp.CvViewLimitAfter = ad.CvViewLimit;

        // Extra days can bring back an ad that expired while the request waited.
        if (ad.Status == JobAdvertisementStatus.Expired && ad.ExpiresAt > now)
        {
            ad.Status = JobAdvertisementStatus.Published;
            ad.ExpiryReminderSentAt = null;
        }
        uow.Repository<JobAdvertisement>().Update(ad);
        uow.Repository<JobAdvertisementCvTopUp>().Update(topUp);

        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == topUp.EmployerId, ct: ct);
        if (employer is not null)
        {
            var limitText = ad.CvViewLimit is { } l ? $"بقى عندك {l} CV" : "بقيت تقدر تفتح CVs من غير حد";
            var daysText = topUp.ExtraDays > 0 ? $"، والإعلان زاد {topUp.ExtraDays} يوم" : string.Empty;
            await notifications.CreateAsync(
                ad.OfficeId, employer.UserId, "JobAdvertisement.CvTopUpPaid",
                $"المكتب أكّد سداد طلب زيادة الـ CVs لإعلان \"{ad.Title}\" — {limitText}{daysText}.",
                nameof(JobAdvertisement), ad.Id, ct);
        }

        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(topUp.ReceiptStorageKey, CancellationToken.None);
            throw;
        }
        return ServiceResult<CvTopUpDto>.Success((await ToDtosAsync([topUp], forOffice: true, ct))[0]);
    }

    public async Task<ServiceResult<CvTopUpDto>> RejectAsync(Guid officeId, Guid reviewerId, Guid topUpId, string reason, CancellationToken ct = default)
    {
        var topUp = await uow.Repository<JobAdvertisementCvTopUp>().FindAsync(t => t.Id == topUpId && t.OfficeId == officeId, ct: ct);
        if (topUp is null) return ServiceResult<CvTopUpDto>.NotFound("الطلب ده مش موجود.");
        if (topUp.Status != CvTopUpStatus.Pending) return ServiceResult<CvTopUpDto>.Conflict("الطلب ده مبقاش مستني.");

        topUp.Status = CvTopUpStatus.Rejected;
        topUp.RejectionReason = reason.Trim();
        topUp.DecidedAt = DateTime.UtcNow;
        topUp.DecidedBy = reviewerId;
        uow.Repository<JobAdvertisementCvTopUp>().Update(topUp);

        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == topUp.JobAdvertisementId, ct: ct);
        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == topUp.EmployerId, ct: ct);
        if (employer is not null)
            await notifications.CreateAsync(
                officeId, employer.UserId, "JobAdvertisement.CvTopUpRejected",
                $"المكتب رفض طلب زيادة الـ CVs لإعلان \"{ad?.Title}\" — السبب: {topUp.RejectionReason}",
                nameof(JobAdvertisement), topUp.JobAdvertisementId, ct);

        await uow.SaveChangesAsync(ct);
        return ServiceResult<CvTopUpDto>.Success((await ToDtosAsync([topUp], forOffice: true, ct))[0]);
    }

    public async Task<ServiceResult<AccountsReceiptFileDto>> GetReceiptAsync(Guid officeId, Guid topUpId, CancellationToken ct = default)
    {
        var topUp = await uow.Repository<JobAdvertisementCvTopUp>().FindAsync(t => t.Id == topUpId && t.OfficeId == officeId, ct: ct);
        if (topUp?.ReceiptStorageKey is null) return ServiceResult<AccountsReceiptFileDto>.NotFound("الإيصال ده مش موجود.");
        return ServiceResult<AccountsReceiptFileDto>.Success(new AccountsReceiptFileDto
        {
            Content = await fileStorage.OpenReadAsync(topUp.ReceiptStorageKey, ct),
            FileName = topUp.ReceiptOriginalFileName ?? "receipt",
            ContentType = topUp.ReceiptContentType ?? "application/octet-stream",
        });
    }

    public async Task<ServiceResult<ExtraCvPriceDto>> GetExtraCvPriceAsync(Guid officeId, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        if (office is null) return ServiceResult<ExtraCvPriceDto>.NotFound("المكتب مش موجود.");
        return ServiceResult<ExtraCvPriceDto>.Success(new ExtraCvPriceDto { ExtraCvPrice = office.ExtraCvPrice });
    }

    public async Task<ServiceResult<ExtraCvPriceDto>> SetExtraCvPriceAsync(Guid officeId, ExtraCvPriceDto dto, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        if (office is null) return ServiceResult<ExtraCvPriceDto>.NotFound("المكتب مش موجود.");
        office.ExtraCvPrice = dto.ExtraCvPrice;
        uow.Repository<EmploymentOffice>().Update(office);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<ExtraCvPriceDto>.Success(new ExtraCvPriceDto { ExtraCvPrice = office.ExtraCvPrice });
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────────────

    private async Task<(Employer? Employer, JobAdvertisement? Ad)> LoadOwnedAsync(Guid userId, Guid adId, CancellationToken ct)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return (null, null);
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == adId && a.EmployerId == employer.Id, ct: ct);
        return (employer, ad);
    }

    /// <summary>Why nothing can be requested right now, or null.</summary>
    private async Task<string?> BlockerAsync(JobAdvertisement ad, bool hasPending, CancellationToken ct)
    {
        if (hasPending) return "في طلب زيادة لسه مستني تأكيد المكتب.";
        var isPaid = await uow.Repository<AdvertisementPayment>().AnyAsync(
            p => p.JobAdvertisementId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct);
        if (!isPaid) return "زيادة الـ CVs بتبقى بعد تأكيد سداد الإعلان نفسه.";
        if (ad.Status is not (JobAdvertisementStatus.Published or JobAdvertisementStatus.Paused))
            return "الإعلان مش شغال دلوقتي — زيادة الـ CVs بتبقى للإعلان المنشور.";
        if (ad.CvViewLimit is null) return "باقتك بتفتح CVs من غير حد.";
        return null;
    }

    /// <summary>Higher active packages of the ad's office that give more CVs, priced at the
    /// difference from what the ad has paid for so far (its package + earlier upgrades).</summary>
    private async Task<List<CvUpgradeOptionDto>> UpgradeOptionsAsync(JobAdvertisement ad, IReadOnlyList<JobAdvertisementCvTopUp> topUps, CancellationToken ct)
    {
        var packages = await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == ad.OfficeId && p.IsActive, ct: ct);
        var original = ad.JobAdvertisementPackageId is { } opid ? packages.FirstOrDefault(p => p.Id == opid)
            ?? await uow.Repository<JobAdvertisementPackage>().FindAsync(p => p.Id == opid, ct: ct) : null;

        var paidUpgrades = topUps.Where(t => t.Kind == CvTopUpKind.PackageUpgrade && t.Status == CvTopUpStatus.Paid)
            .OrderBy(t => t.PaidAt).ToList();
        var currentPackageId = paidUpgrades.LastOrDefault()?.ToPackageId ?? ad.JobAdvertisementPackageId;
        var currentLevel = packages.FirstOrDefault(p => p.Id == currentPackageId)?.Level ?? original?.Level ?? 0;
        var paidSoFar = (ad.PackagePrice ?? original?.Price ?? 0) + paidUpgrades.Sum(t => t.Amount);
        var daysSoFar = (ad.PackageDurationDays ?? original?.DurationDays ?? 0) + paidUpgrades.Sum(t => t.ExtraDays);

        return packages
            .Where(p => p.Level > currentLevel && (p.CvViewLimit is null || p.CvViewLimit > (ad.CvViewLimit ?? int.MaxValue)))
            .OrderBy(p => p.Level)
            .Select(p => new CvUpgradeOptionDto
            {
                PackageId = p.Id,
                Name = p.Name,
                CvViewLimit = p.CvViewLimit,
                DurationDays = p.DurationDays,
                ExtraDays = Math.Max(0, p.DurationDays - daysSoFar),
                Amount = Math.Max(0, p.Price - paidSoFar),
                Currency = p.Currency,
            })
            .ToList();
    }

    private async Task<List<CvTopUpDto>> ToDtosAsync(IReadOnlyCollection<JobAdvertisementCvTopUp> topUps, bool forOffice, CancellationToken ct)
    {
        var userIds = topUps.Select(t => t.RequestedBy).Distinct().ToList();
        var names = userIds.Count == 0 ? [] :
            (await uow.Repository<ApplicationUser>().ListAsync(u => userIds.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);
        return topUps.OrderByDescending(t => t.RequestedAt).Select(t => new CvTopUpDto
        {
            Id = t.Id,
            JobAdvertisementId = t.JobAdvertisementId,
            Kind = t.Kind.ToString(),
            ToPackageName = t.ToPackageName,
            ExtraCvCount = t.ExtraCvCount,
            ExtraDays = t.ExtraDays,
            Amount = t.Amount,
            Currency = t.Currency,
            Status = t.Status.ToString(),
            RequestedAt = t.RequestedAt,
            RequestedByName = names.GetValueOrDefault(t.RequestedBy),
            PaidAt = t.PaidAt,
            CvViewLimitBefore = t.CvViewLimitBefore,
            CvViewLimitAfter = t.CvViewLimitAfter,
            RejectionReason = t.RejectionReason,
            ReceiptUrl = forOffice && t.ReceiptStorageKey is not null ? $"/api/office/accounts/cv-topups/{t.Id}/receipt" : null,
        }).ToList();
    }

    private static string Money(decimal amount) => amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    private static string CurrencyName(string currency) => currency == "EGP" ? "جنيه" : currency;
}

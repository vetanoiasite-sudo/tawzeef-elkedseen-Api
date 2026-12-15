using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Refunds;

/// <summary>Refunds for paid ads (confirmed 2026-12-08). The office refunds all of a payment or part
/// of it (an amount, or a percentage that's turned into an amount), uploads the transfer image, and
/// the ad closes on the spot. One refund per payment. The accounts table (AccountsService) shows it
/// as a red, negative row; the accountant only reviews it — there's no approve/reject step.</summary>
public class AdvertisementRefundService(
    IUnitOfWork uow, INotificationService notificationService, IFileStorage fileStorage,
    IConfiguration configuration, UserManager<ApplicationUser> userManager) : IAdvertisementRefundService
{
    private static readonly string[] ReceiptAllowedMimeTypes = ["application/pdf", "image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<RefundDto>> RefundJobAdAsync(
        Guid officeId, Guid userId, Guid adId, RefundInputDto input,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == adId && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<RefundDto>.NotFound("الإعلان ده مش موجود.");

        var payment = await uow.Repository<AdvertisementPayment>().FindAsync(
            p => p.JobAdvertisementId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct: ct);
        if (payment is null) return ServiceResult<RefundDto>.Conflict("الإعلان ده ملوش دفع متأكد — مفيش حاجة تترجع.");

        var refundResult = await CreateRefundAsync(
            officeId, userId, AdvertisementKind.Job, payment.Id, ad.Id, payment.Amount, payment.Currency, input,
            receiptContent, receiptFileName, receiptContentType, receiptFileSizeBytes, ct);
        if (!refundResult.IsSuccess) return refundResult;

        // The ad closes with the refund (confirmed 2026-12-08), whatever state it was in.
        if (ad.Status != JobAdvertisementStatus.Closed)
        {
            ad.Status = JobAdvertisementStatus.Closed;
            ad.ClosedAt ??= DateTime.UtcNow;
            uow.Repository<JobAdvertisement>().Update(ad);
        }

        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == ad.EmployerId, ct: ct);
        if (employer is not null)
            await notificationService.CreateAsync(ad.OfficeId, employer.UserId, "JobAdvertisement.Refunded",
                $"اترجعلك {FormatMoney(refundResult.Data!.Amount, refundResult.Data.Currency)} من فلوس إعلانك \"{ad.Title}\"، والإعلان اتقفل.",
                nameof(JobAdvertisement), ad.Id, ct);

        await uow.SaveChangesAsync(ct);
        return refundResult;
    }

    public async Task<ServiceResult<RefundDto>> RefundCommercialAdAsync(
        Guid officeId, Guid userId, Guid adId, RefundInputDto input,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default)
    {
        var ad = await uow.Repository<CommercialAd>().FindAsync(a => a.Id == adId && a.OfficeId == officeId, ct: ct);
        if (ad is null) return ServiceResult<RefundDto>.NotFound("الإعلان ده مش موجود.");

        var payment = await uow.Repository<CommercialAdPayment>().FindAsync(
            p => p.CommercialAdId == ad.Id && p.PaymentStatus == PaymentStatus.Paid, ct: ct);
        if (payment is null) return ServiceResult<RefundDto>.Conflict("الإعلان ده ملوش دفع متأكد — مفيش حاجة تترجع.");

        var refundResult = await CreateRefundAsync(
            officeId, userId, AdvertisementKind.Commercial, payment.Id, ad.Id, payment.Amount, payment.Currency, input,
            receiptContent, receiptFileName, receiptContentType, receiptFileSizeBytes, ct);
        if (!refundResult.IsSuccess) return refundResult;

        if (ad.Status != CommercialAdStatus.Closed)
        {
            ad.Status = CommercialAdStatus.Closed;
            ad.ClosedAt ??= DateTime.UtcNow;
            uow.Repository<CommercialAd>().Update(ad);
        }

        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.Id == ad.AdvertiserId, ct: ct);
        if (advertiser is not null)
            await notificationService.CreateAsync(ad.OfficeId, advertiser.UserId, "CommercialAd.Refunded",
                $"اترجعلك {FormatMoney(refundResult.Data!.Amount, refundResult.Data.Currency)} من فلوس إعلانك التجاري \"{ad.Title}\"، والإعلان اتقفل.",
                nameof(CommercialAd), ad.Id, ct);

        await uow.SaveChangesAsync(ct);
        return refundResult;
    }

    /// <summary>Validates, stores the transfer image and saves the refund row (committed first, so
    /// a double-click that loses the race on the unique index deletes its file and stops here).</summary>
    private async Task<ServiceResult<RefundDto>> CreateRefundAsync(
        Guid officeId, Guid userId, AdvertisementKind kind, Guid paymentId, Guid adId, decimal paid, string currency,
        RefundInputDto input, Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct)
    {
        if (await uow.Repository<AdvertisementRefund>().AnyAsync(r => r.Kind == kind && r.PaymentId == paymentId, ct))
            return ServiceResult<RefundDto>.Conflict("الإعلان ده اتعمله استرداد قبل كده.");

        decimal amount;
        decimal? percent = null;
        switch (input.Mode)
        {
            case RefundMode.Full:
                amount = paid;
                break;
            case RefundMode.Amount:
                if (input.Value is not > 0) return ServiceResult<RefundDto>.Invalid("اكتب المبلغ اللي هيترجع.");
                amount = decimal.Round(input.Value.Value, 2);
                break;
            case RefundMode.Percent:
                if (input.Value is not (> 0 and <= 100)) return ServiceResult<RefundDto>.Invalid("النسبة لازم تكون أكبر من 0 ومش أكتر من 100.");
                percent = decimal.Round(input.Value.Value, 2);
                amount = decimal.Round(paid * percent.Value / 100m, 2, MidpointRounding.AwayFromZero);
                break;
            default:
                return ServiceResult<RefundDto>.Invalid("نوع الاسترداد مش معروف.");
        }
        if (amount <= 0) return ServiceResult<RefundDto>.Invalid("المبلغ اللي هيترجع لازم يكون أكبر من صفر.");
        if (amount > paid)
            return ServiceResult<RefundDto>.Invalid($"المبلغ اللي هيترجع أكبر من المدفوع ({FormatMoney(paid, currency)}).");

        if (!ReceiptAllowedMimeTypes.Contains(receiptContentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<RefundDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ PDF وJPG وPNG.");
        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (receiptFileSizeBytes <= 0 || receiptFileSizeBytes > maxSizeBytes)
            return ServiceResult<RefundDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var storageKey = await fileStorage.SaveAsync(receiptContent, receiptFileName, receiptContentType, ct);
        var refund = new AdvertisementRefund
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            Kind = kind,
            PaymentId = paymentId,
            AdvertisementId = adId,
            Amount = amount,
            Currency = currency,
            Percent = percent,
            RefundedAt = DateTime.UtcNow,
            RefundedBy = userId,
            ReceiptStorageKey = storageKey,
            ReceiptOriginalFileName = receiptFileName,
            ReceiptContentType = receiptContentType,
        };
        await uow.Repository<AdvertisementRefund>().AddAsync(refund, ct);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await fileStorage.DeleteAsync(storageKey, CancellationToken.None);
            throw; // the unique index turns a concurrent second refund into a 409
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        return ServiceResult<RefundDto>.Success(ToDto(refund, user?.FullName));
    }

    public async Task<Dictionary<Guid, RefundDto>> LoadForPaymentsAsync(AdvertisementKind kind, IReadOnlyCollection<Guid> paymentIds, CancellationToken ct = default)
    {
        if (paymentIds.Count == 0) return [];
        var refunds = await uow.Repository<AdvertisementRefund>().ListAsync(r => r.Kind == kind && paymentIds.Contains(r.PaymentId), ct: ct);
        var names = await LoadNamesAsync(refunds.Select(r => r.RefundedBy), ct);
        return refunds.ToDictionary(r => r.PaymentId, r => ToDto(r, names.GetValueOrDefault(r.RefundedBy)));
    }

    public async Task<HashSet<Guid>> LoadRefundedAdIdsAsync(AdvertisementKind kind, IReadOnlyCollection<Guid> adIds, CancellationToken ct = default)
    {
        if (adIds.Count == 0) return [];
        var refunds = await uow.Repository<AdvertisementRefund>().ListAsync(r => r.Kind == kind && adIds.Contains(r.AdvertisementId), ct: ct);
        return refunds.Select(r => r.AdvertisementId).ToHashSet();
    }

    public async Task<ServiceResult<RefundReceiptFileDto>> GetReceiptAsync(Guid officeId, Guid refundId, AdvertisementKind? kind, CancellationToken ct = default)
    {
        var refund = await uow.Repository<AdvertisementRefund>().FindAsync(
            r => r.Id == refundId && r.OfficeId == officeId && (kind == null || r.Kind == kind), ct: ct);
        if (refund is null) return ServiceResult<RefundReceiptFileDto>.NotFound("الاسترداد ده مش موجود.");

        return ServiceResult<RefundReceiptFileDto>.Success(new RefundReceiptFileDto
        {
            Content = await fileStorage.OpenReadAsync(refund.ReceiptStorageKey, ct),
            FileName = refund.ReceiptOriginalFileName,
            ContentType = refund.ReceiptContentType,
        });
    }

    private async Task<Dictionary<Guid, string>> LoadNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var id in userIds.Distinct())
        {
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is not null) names[id] = user.FullName;
        }
        return names;
    }

    private static RefundDto ToDto(AdvertisementRefund r, string? refundedByName) => new()
    {
        Id = r.Id,
        Amount = r.Amount,
        Currency = r.Currency,
        Percent = r.Percent,
        RefundedAt = r.RefundedAt,
        RefundedByName = refundedByName,
        ReceiptUrl = r.Kind == AdvertisementKind.Job
            ? $"/api/office/job-advertisements/refunds/{r.Id}/receipt"
            : $"/api/office/commercial-ads/refunds/{r.Id}/receipt",
    };

    private static string FormatMoney(decimal amount, string currency) =>
        $"{amount:0.##} {(currency == "EGP" ? "جنيه" : currency)}";
}

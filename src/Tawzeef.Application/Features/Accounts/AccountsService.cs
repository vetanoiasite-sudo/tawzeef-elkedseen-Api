using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Accounts;

/// <summary>2026-12-08: the ledger covers every money movement of the office — job-ad payments,
/// commercial-ad payments (missing before) and refunds (negative rows, deducted from the totals),
/// for a month or one day of it. A month's rows are few, so they're merged and paged in memory.</summary>
public class AccountsService(IUnitOfWork uow, IFileStorage fileStorage) : IAccountsService
{
    public async Task<ServiceResult<PagedResult<AccountsPaymentListItemDto>>> SearchAsync(
        Guid officeId, AccountsQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;
        var (rangeStart, rangeEnd) = ResolveRange(query.Year, query.Month, query.Day);

        var entries = await LoadLedgerAsync(officeId, rangeStart, rangeEnd, ct);
        if (!string.IsNullOrWhiteSpace(query.EmployerName))
        {
            var name = query.EmployerName.Trim();
            entries = entries.Where(e => e.EmployerDisplayName.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var ordered = entries.OrderByDescending(e => e.PaidAt).ToList();
        return ServiceResult<PagedResult<AccountsPaymentListItemDto>>.Success(new PagedResult<AccountsPaymentListItemDto>
        {
            Items = ordered.Skip(pageIndex * pageSize).Take(pageSize).ToList(),
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = ordered.Count,
        });
    }

    public async Task<ServiceResult<AccountsMonthSummaryDto>> GetMonthSummaryAsync(
        Guid officeId, int? year, int? month, int? day, CancellationToken ct = default)
    {
        var (rangeStart, rangeEnd) = ResolveRange(year, month, day);
        var entries = await LoadLedgerAsync(officeId, rangeStart, rangeEnd, ct);
        var payments = entries.Where(e => e.Kind != AccountsEntryKinds.Refund).ToList();
        var refunds = entries.Where(e => e.Kind == AccountsEntryKinds.Refund).ToList();
        var local = EgyptTime.FromUtc(rangeStart);

        var totalIn = payments.Sum(e => e.Amount);
        var totalRefunded = -refunds.Sum(e => e.Amount);
        return ServiceResult<AccountsMonthSummaryDto>.Success(new AccountsMonthSummaryDto
        {
            Year = local.Year,
            Month = local.Month,
            Day = day is >= 1 and <= 31 ? local.Day : null,
            TotalIn = totalIn,
            TotalRefunded = totalRefunded,
            TotalAmount = totalIn - totalRefunded,
            Currency = entries.Select(e => e.Currency).FirstOrDefault() ?? "EGP",
            PaymentsCount = payments.Count,
            RefundsCount = refunds.Count,
        });
    }

    public async Task<ServiceResult<AccountsReceiptFileDto>> GetReceiptAsync(
        Guid officeId, Guid paymentId, AdvertisementKind kind, CancellationToken ct = default)
    {
        (string Key, string Name, string Type)? file = kind == AdvertisementKind.Job
            ? await uow.Repository<AdvertisementPayment>().FindAsync(p => p.Id == paymentId && p.OfficeId == officeId, ct: ct) is { } jp
                ? (jp.ReceiptStorageKey, jp.ReceiptOriginalFileName, jp.ReceiptContentType) : null
            : await uow.Repository<CommercialAdPayment>().FindAsync(p => p.Id == paymentId && p.OfficeId == officeId, ct: ct) is { } cp
                ? (cp.ReceiptStorageKey, cp.ReceiptOriginalFileName, cp.ReceiptContentType) : null;
        if (file is null) return ServiceResult<AccountsReceiptFileDto>.NotFound("الدفعة دي مش موجودة.");

        return ServiceResult<AccountsReceiptFileDto>.Success(new AccountsReceiptFileDto
        {
            Content = await fileStorage.OpenReadAsync(file.Value.Key, ct),
            FileName = file.Value.Name,
            ContentType = file.Value.Type,
        });
    }

    public async Task<List<AccountsPaymentListItemDto>> LoadLedgerAsync(Guid officeId, DateTime start, DateTime end, CancellationToken ct)
    {
        var jobPayments = await uow.Repository<AdvertisementPayment>().ListAsync(
            p => p.OfficeId == officeId && p.PaymentStatus == PaymentStatus.Paid && p.PaidAt >= start && p.PaidAt < end, ct: ct);
        var commercialPayments = await uow.Repository<CommercialAdPayment>().ListAsync(
            p => p.OfficeId == officeId && p.PaymentStatus == PaymentStatus.Paid && p.PaidAt >= start && p.PaidAt < end, ct: ct);
        var refunds = await uow.Repository<AdvertisementRefund>().ListAsync(
            r => r.OfficeId == officeId && r.RefundedAt >= start && r.RefundedAt < end, ct: ct);
        // 2026-12-09: paid CV top-ups (package upgrade / extra CVs) are money in too.
        var topUps = await uow.Repository<JobAdvertisementCvTopUp>().ListAsync(
            t => t.OfficeId == officeId && t.Status == CvTopUpStatus.Paid && t.PaidAt >= start && t.PaidAt < end, ct: ct);

        // Ads behind every row — refunds point at ads whose payments may be outside this period.
        var jobAdIds = jobPayments.Select(p => p.JobAdvertisementId)
            .Concat(refunds.Where(r => r.Kind == AdvertisementKind.Job).Select(r => r.AdvertisementId))
            .Concat(topUps.Select(t => t.JobAdvertisementId)).Distinct().ToList();
        var commercialAdIds = commercialPayments.Select(p => p.CommercialAdId)
            .Concat(refunds.Where(r => r.Kind == AdvertisementKind.Commercial).Select(r => r.AdvertisementId)).Distinct().ToList();
        var jobAds = jobAdIds.Count == 0 ? [] : await uow.Repository<JobAdvertisement>().ListAsync(a => jobAdIds.Contains(a.Id), ct: ct);
        var commercialAds = commercialAdIds.Count == 0 ? [] : await uow.Repository<CommercialAd>().ListAsync(a => commercialAdIds.Contains(a.Id), ct: ct);
        var jobAdsById = jobAds.ToDictionary(a => a.Id);
        var commercialAdsById = commercialAds.ToDictionary(a => a.Id);

        var employerIds = jobAds.Select(a => a.EmployerId).Distinct().ToList();
        var employerNames = employerIds.Count == 0 ? [] :
            (await uow.Repository<Employer>().ListAsync(e => employerIds.Contains(e.Id), ct: ct)).ToDictionary(e => e.Id, e => e.DisplayName);
        var advertiserIds = commercialAds.Select(a => a.AdvertiserId).Distinct().ToList();
        var advertiserNames = advertiserIds.Count == 0 ? [] :
            (await uow.Repository<Advertiser>().ListAsync(a => advertiserIds.Contains(a.Id), ct: ct)).ToDictionary(a => a.Id, a => a.DisplayName);

        var staffIds = jobPayments.Select(p => p.RecordedBy).Concat(commercialPayments.Select(p => p.RecordedBy))
            .Concat(refunds.Select(r => r.RefundedBy)).Concat(topUps.Where(t => t.RecordedBy != null).Select(t => t.RecordedBy!.Value)).Distinct().ToList();
        var staffNames = staffIds.Count == 0 ? [] :
            (await uow.Repository<ApplicationUser>().ListAsync(u => staffIds.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);

        var jobPackageIds = jobAds.Where(a => a.JobAdvertisementPackageId != null).Select(a => a.JobAdvertisementPackageId!.Value).Distinct().ToList();
        var jobPackages = jobPackageIds.Count == 0 ? new Dictionary<Guid, JobAdvertisementPackage>() :
            (await uow.Repository<JobAdvertisementPackage>().ListAsync(p => jobPackageIds.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);
        var commercialPackageIds = commercialAds.Where(a => a.CommercialAdPackageId != null).Select(a => a.CommercialAdPackageId!.Value).Distinct().ToList();
        var commercialPackages = commercialPackageIds.Count == 0 ? new Dictionary<Guid, CommercialAdPackage>() :
            (await uow.Repository<CommercialAdPackage>().ListAsync(p => commercialPackageIds.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);

        string JobPayer(Guid adId) => jobAdsById.TryGetValue(adId, out var ad) ? employerNames.GetValueOrDefault(ad.EmployerId, string.Empty) : string.Empty;
        string CommercialPayer(Guid adId) => commercialAdsById.TryGetValue(adId, out var ad) ? advertiserNames.GetValueOrDefault(ad.AdvertiserId, string.Empty) : string.Empty;

        var entries = new List<AccountsPaymentListItemDto>();
        foreach (var p in jobPayments)
        {
            var ad = jobAdsById.GetValueOrDefault(p.JobAdvertisementId);
            var package = ad?.JobAdvertisementPackageId is { } pid ? jobPackages.GetValueOrDefault(pid) : null;
            var isOld = AgreedPackageTerms.IsOldPrice(p.Amount, p.Currency, package);
            entries.Add(new AccountsPaymentListItemDto
            {
                Id = p.Id,
                Kind = AccountsEntryKinds.JobAdPayment,
                AdKind = nameof(AdvertisementKind.Job),
                AdTitle = ad?.Title ?? string.Empty,
                EmployerDisplayName = JobPayer(p.JobAdvertisementId),
                Amount = p.Amount,
                Currency = p.Currency,
                PaidAt = p.PaidAt,
                RecordedByName = staffNames.GetValueOrDefault(p.RecordedBy, string.Empty),
                ReceiptUrl = $"/api/office/accounts/payments/{p.Id}/receipt",
                IsOldPrice = isOld,
                CurrentPackagePrice = isOld ? package!.Price : null,
                PackageName = package?.Name,
            });
        }
        foreach (var p in commercialPayments)
        {
            var ad = commercialAdsById.GetValueOrDefault(p.CommercialAdId);
            var package = ad?.CommercialAdPackageId is { } pid ? commercialPackages.GetValueOrDefault(pid) : null;
            var isOld = package is not null && (package.Price != p.Amount || package.Currency != p.Currency);
            entries.Add(new AccountsPaymentListItemDto
            {
                Id = p.Id,
                Kind = AccountsEntryKinds.CommercialAdPayment,
                AdKind = nameof(AdvertisementKind.Commercial),
                AdTitle = ad?.Title ?? string.Empty,
                EmployerDisplayName = CommercialPayer(p.CommercialAdId),
                Amount = p.Amount,
                Currency = p.Currency,
                PaidAt = p.PaidAt,
                RecordedByName = staffNames.GetValueOrDefault(p.RecordedBy, string.Empty),
                ReceiptUrl = $"/api/office/accounts/commercial-payments/{p.Id}/receipt",
                IsOldPrice = isOld,
                CurrentPackagePrice = isOld ? package!.Price : null,
                PackageName = package?.Name,
            });
        }
        foreach (var r in refunds)
        {
            var isJob = r.Kind == AdvertisementKind.Job;
            entries.Add(new AccountsPaymentListItemDto
            {
                Id = r.Id,
                Kind = AccountsEntryKinds.Refund,
                AdKind = r.Kind.ToString(),
                AdTitle = isJob ? jobAdsById.GetValueOrDefault(r.AdvertisementId)?.Title ?? string.Empty
                                : commercialAdsById.GetValueOrDefault(r.AdvertisementId)?.Title ?? string.Empty,
                EmployerDisplayName = isJob ? JobPayer(r.AdvertisementId) : CommercialPayer(r.AdvertisementId),
                Amount = -r.Amount,
                Currency = r.Currency,
                PaidAt = r.RefundedAt,
                RecordedByName = staffNames.GetValueOrDefault(r.RefundedBy, string.Empty),
                ReceiptUrl = $"/api/office/accounts/refunds/{r.Id}/receipt",
                RefundPercent = r.Percent,
            });
        }
        foreach (var t in topUps)
        {
            entries.Add(new AccountsPaymentListItemDto
            {
                Id = t.Id,
                Kind = AccountsEntryKinds.CvTopUp,
                AdKind = nameof(AdvertisementKind.Job),
                AdTitle = jobAdsById.GetValueOrDefault(t.JobAdvertisementId)?.Title ?? string.Empty,
                EmployerDisplayName = JobPayer(t.JobAdvertisementId),
                Amount = t.Amount,
                Currency = t.Currency,
                PaidAt = t.PaidAt,
                RecordedByName = t.RecordedBy is { } by ? staffNames.GetValueOrDefault(by, string.Empty) : string.Empty,
                ReceiptUrl = $"/api/office/accounts/cv-topups/{t.Id}/receipt",
                PackageName = t.Kind == CvTopUpKind.PackageUpgrade ? t.ToPackageName : null,
                ExtraCvCount = t.ExtraCvCount,
            });
        }

        // El-Kedseen 2026-12-10: course money recorded by محاسب الكورسات — payments in, and refunds
        // as ordinary (red, deducted) Refund rows.
        var coursePayments = await uow.Repository<OfficeCoursePayment>().ListAsync(
            p => p.OfficeId == officeId && p.IsActive && p.PaidAt >= start && p.PaidAt < end, ct: ct);
        if (coursePayments.Count > 0)
        {
            var courseIds = coursePayments.Select(p => p.CourseId).Distinct().ToList();
            var courseTitles = (await uow.Repository<OfficeCourse>().ListAsync(c => courseIds.Contains(c.Id), ct: ct)).ToDictionary(c => c.Id, c => c.Title);
            var recorderIds = coursePayments.Select(p => p.RecordedBy).Distinct().ToList();
            var recorderNames = (await uow.Repository<ApplicationUser>().ListAsync(u => recorderIds.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);
            foreach (var p in coursePayments)
            {
                entries.Add(new AccountsPaymentListItemDto
                {
                    Id = p.Id,
                    Kind = p.IsRefund ? AccountsEntryKinds.Refund : AccountsEntryKinds.CoursePayment,
                    AdKind = "Course",
                    AdTitle = courseTitles.GetValueOrDefault(p.CourseId, string.Empty),
                    EmployerDisplayName = p.PayerName,
                    Amount = p.IsRefund ? -p.Amount : p.Amount,
                    Currency = p.Currency,
                    PaidAt = p.PaidAt,
                    RecordedByName = recorderNames.GetValueOrDefault(p.RecordedBy, string.Empty),
                    ReceiptUrl = p.ReceiptStorageKey is null ? string.Empty : $"/api/office/accounts/course-payments/{p.Id}/receipt",
                });
            }
        }
        return entries;
    }

    /// <summary>Defaults to the current month when both are omitted. Confirmed 2026-12-03: the
    /// month (and now the day) is an EGYPT calendar period, returned as the matching UTC range for
    /// querying the UTC-stored dates.</summary>
    private static (DateTime Start, DateTime End) ResolveRange(int? year, int? month, int? day)
    {
        var now = EgyptTime.Now;
        var y = year ?? now.Year;
        var m = month is >= 1 and <= 12 ? month.Value : now.Month;
        var monthStart = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Unspecified);
        if (day is >= 1 and <= 31 && day.Value <= DateTime.DaysInMonth(y, m))
        {
            var dayStart = monthStart.AddDays(day.Value - 1);
            return (EgyptTime.ToUtc(dayStart), EgyptTime.ToUtc(dayStart.AddDays(1)));
        }
        return (EgyptTime.ToUtc(monthStart), EgyptTime.ToUtc(monthStart.AddMonths(1)));
    }
}

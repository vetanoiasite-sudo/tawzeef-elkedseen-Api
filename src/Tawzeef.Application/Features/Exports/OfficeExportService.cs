using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.Complaints;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Interviews;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Entities.Platform;
using Tawzeef.Domain.Entities.Suggestions;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Exports;

/// <summary>IOfficeExportService's doc comment. The list files reuse the screens' own list services
/// page by page, so a file always holds the same people/ads/payments the screen would show for the
/// same filters — then adds the full details for each.</summary>
public class OfficeExportService(
    IUnitOfWork uow,
    IExcelBuilder excel,
    IJobSeekerReviewService jobSeekers,
    IEmployerReviewService employers,
    IJobAdvertisementReviewService jobAds,
    IAccountsService accounts) : IOfficeExportService
{
    private const int PageSize = 100;

    // ───────────── الباحثين عن عمل ─────────────

    public async Task<ServiceResult<ExcelFileDto>> JobSeekersAsync(
        Guid officeId, Guid userId, JobSeekerReviewQueryDto query, CancellationToken ct = default)
    {
        var items = await AllPagesAsync(i => { query.PageIndex = i; query.PageSize = PageSize; return jobSeekers.ListQueueAsync(officeId, query, ct); });
        if (items is null) return ServiceResult<ExcelFileDto>.Invalid("مقدرناش نجهّز الملف، حاول تاني.");

        var ids = items.Select(i => i.Id).ToList();
        var profiles = ids.Count == 0 ? [] : (await uow.Repository<JobSeekerProfile>().ListAsync(p => ids.Contains(p.Id), ct: ct)).ToDictionary(p => p.Id);
        var applications = ids.Count == 0 ? [] : (await uow.Repository<JobSeekerOfficeApplication>().ListAsync(
            a => a.OfficeId == officeId && ids.Contains(a.JobSeekerId), ct: ct)).ToDictionary(a => a.JobSeekerId);
        var categoryNames = await CategoryNamesAsync(profiles.Values.Where(p => p.DesiredCategoryId.HasValue).Select(p => p.DesiredCategoryId!.Value), ct);
        var today = DateOnly.FromDateTime(EgyptTime.Now);

        var rows = new List<object?[]>();
        foreach (var item in items)
        {
            if (!profiles.TryGetValue(item.Id, out var p)) continue;
            var a = applications.GetValueOrDefault(p.Id);
            rows.Add([
                p.FullName, p.NationalId, p.MobileNumber, p.Email,
                ExcelLabels.OfGender(p.Gender), p.DateOfBirth, Age(p.DateOfBirth, today),
                p.Governorate, p.City, p.Address,
                ExcelLabels.OfSocialStatus(p.SocialStatus),
                Conscription(p),
                p.JobTitle,
                p.DesiredCategoryId is { } cid ? categoryNames.GetValueOrDefault(cid) : null,
                ExcelLabels.OfCareerLevel(p.CareerLevel), ExcelLabels.OfDetailedCareerLevel(p.DetailedCareerLevel),
                Education(p), p.YearsOfExperience is { } y ? (int)y : null,
                p.HasComputerSkills ? (string.IsNullOrWhiteSpace(p.ComputerSkillsDetail) ? "نعم" : $"نعم — {p.ComputerSkillsDetail}") : "لا",
                p.Skills,
                ExcelLabels.OfReviewStatus(item.ReviewStatus), a?.RejectionReason ?? a?.SuspensionReason,
                a?.EmployedAt is not null && a.LeftJobAt is null ? "متوظف" : a?.LeftJobAt is not null ? "ساب الشغل" : "لأ",
                Egypt(p.CreationDate), Egypt(a?.ApprovedAt), Egypt(item.LastUpdatedAt),
                item.ValidComplaintCount,
                p.EnteredByOfficeId.HasValue ? "داتا إنتري" : "سجّل بنفسه",
            ]);
        }

        string[] headers =
        [
            "الاسم", "الرقم القومي", "الموبايل", "الإيميل",
            "النوع", "تاريخ الميلاد", "السن",
            "المحافظة", "المدينة", "العنوان",
            "الحالة الاجتماعية", "الموقف من التجنيد",
            "المسمى الوظيفي", "القطاع",
            "المستوى الوظيفي", "التدرج الوظيفي",
            "المؤهل", "سنين الخبرة", "الكمبيوتر", "المهارات",
            "حالة الملف", "سبب الرفض أو الإيقاف", "التوظيف",
            "تاريخ التسجيل", "تاريخ الموافقة", "آخر تحديث",
            "شكاوى صحيحة", "طريقة التسجيل",
        ];

        var filters = Describe(("الحالة", ExcelLabels.OfReviewStatus(query.ReviewStatus)), ("الاسم", query.Name), ("المدينة", query.City), ("البحث", query.Search));
        return await FileAsync(officeId, userId, "الباحثين عن عمل", filters, [new ExcelSheet("الباحثين عن عمل", headers, rows)], ct);
    }

    // ───────────── الشركات ─────────────

    public async Task<ServiceResult<ExcelFileDto>> EmployersAsync(
        Guid officeId, Guid userId, EmployerReviewQueryDto query, CancellationToken ct = default)
    {
        var items = await AllPagesAsync(i => { query.PageIndex = i; query.PageSize = PageSize; return employers.ListQueueAsync(officeId, query, ct); });
        if (items is null) return ServiceResult<ExcelFileDto>.Invalid("مقدرناش نجهّز الملف، حاول تاني.");

        var ids = items.Select(i => i.Id).ToList();
        var companies = ids.Count == 0 ? [] : (await uow.Repository<Employer>().ListAsync(e => ids.Contains(e.Id), ct: ct)).ToDictionary(e => e.Id);
        var applications = ids.Count == 0 ? [] : (await uow.Repository<EmployerOfficeApplication>().ListAsync(
            a => a.OfficeId == officeId && ids.Contains(a.EmployerId), ct: ct)).ToDictionary(a => a.EmployerId);
        var ads = ids.Count == 0 ? [] : await uow.Repository<JobAdvertisement>().ListAsync(a => a.OfficeId == officeId && ids.Contains(a.EmployerId), ct: ct);
        var adsByEmployer = ads.GroupBy(a => a.EmployerId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<object?[]>();
        foreach (var item in items)
        {
            if (!companies.TryGetValue(item.Id, out var e)) continue;
            var a = applications.GetValueOrDefault(e.Id);
            var employerAds = adsByEmployer.GetValueOrDefault(e.Id) ?? [];
            rows.Add([
                e.DisplayName, e.LegalName, ExcelLabels.OfBusinessType(e.BusinessType), e.BusinessActivity,
                e.RepresentativeName, e.RepresentativeRole, e.CompanyPhone, e.CompanyEmail,
                e.HiringContactName, e.HiringContactPhone, e.HiringContactEmail,
                e.Governorate, e.City, e.Address, e.Website,
                ExcelLabels.OfReviewStatus(item.VerificationStatus), a?.RejectionReason,
                ExcelLabels.OfCooperation(item.CooperationStatus), a?.CooperationStoppedReason,
                employerAds.Count, employerAds.Count(x => x.Status == JobAdvertisementStatus.Published),
                Egypt(e.CreationDate), Egypt(a?.ApprovedAt), Egypt(item.LastUpdatedAt),
                item.ValidComplaintCount,
            ]);
        }

        string[] headers =
        [
            "اسم الشركة", "الاسم القانوني", "نوع النشاط", "النشاط التجاري",
            "اسم الممثل", "صفة الممثل", "تليفون الشركة", "إيميل الشركة",
            "مسئول التوظيف", "رقم مسئول التوظيف", "إيميل مسئول التوظيف",
            "المحافظة", "المدينة", "العنوان", "الموقع / الصفحة",
            "حالة التوثيق", "سبب الرفض", "التعاون", "سبب إيقاف التعاون",
            "عدد الإعلانات", "إعلانات منشورة دلوقتي",
            "تاريخ التسجيل", "تاريخ الموافقة", "آخر تحديث",
            "شكاوى صحيحة",
        ];

        var filters = Describe(("الحالة", ExcelLabels.OfReviewStatus(query.VerificationStatus)), ("الاسم", query.DisplayName), ("المدينة", query.City), ("البحث", query.Search));
        return await FileAsync(officeId, userId, "الشركات", filters, [new ExcelSheet("الشركات", headers, rows)], ct);
    }

    // ───────────── الإعلانات الوظيفية ─────────────

    public async Task<ServiceResult<ExcelFileDto>> JobAdvertisementsAsync(
        Guid officeId, Guid userId, JobAdvertisementQueryDto query, CancellationToken ct = default)
    {
        var items = await AllPagesAsync(i => { query.PageIndex = i; query.PageSize = PageSize; return jobAds.ListQueueAsync(officeId, query, ct); });
        if (items is null) return ServiceResult<ExcelFileDto>.Invalid("مقدرناش نجهّز الملف، حاول تاني.");

        var ids = items.Select(i => i.Id).ToList();
        var ads = ids.Count == 0 ? [] : (await uow.Repository<JobAdvertisement>().ListAsync(a => ids.Contains(a.Id), ct: ct)).ToDictionary(a => a.Id);
        var applications = ids.Count == 0 ? [] : await uow.Repository<JobApplication>().ListAsync(a => ids.Contains(a.JobAdvertisementId), ct: ct);
        var applicationIds = applications.Select(a => a.Id).ToList();
        var interviews = applicationIds.Count == 0 ? [] : await uow.Repository<Interview>().ListAsync(i => applicationIds.Contains(i.JobApplicationId), ct: ct);
        var appsByAd = applications.GroupBy(a => a.JobAdvertisementId).ToDictionary(g => g.Key, g => g.ToList());
        var interviewedApps = interviews.Select(i => i.JobApplicationId).ToHashSet();

        var rows = new List<object?[]>();
        foreach (var item in items)
        {
            var ad = ads.GetValueOrDefault(item.Id);
            var adApps = appsByAd.GetValueOrDefault(item.Id) ?? [];
            rows.Add([
                item.Title, item.EmployerDisplayName, item.CategoryName, item.RequiredJobTitle,
                ad?.Governorate, item.City, item.VacancyCount, ad?.SalaryMin,
                item.Package?.Name, ad?.PackagePrice ?? item.Package?.Price,
                ExcelLabels.OfAdStatus(item.Status), ad?.RejectionReason,
                item.IsRefunded ? "اترد" : item.IsPaid ? "اتدفع" : "لسه",
                item.PaidAmount,
                Egypt(item.SubmittedAt), Egypt(ad?.ApprovedAt), Egypt(item.PublishedAt), Egypt(item.ExpiresAt),
                Egypt(item.PaymentDueAt), Egypt(item.StoppedForNonPaymentAt),
                adApps.Count(a => a.WithdrawnAt is null), adApps.Count(a => interviewedApps.Contains(a.Id)), adApps.Count(a => a.HiredAt is not null),
                ad?.CvViewsUsed, ad?.CvViewLimit is { } limit ? limit : (object?)"غير محدود",
            ]);
        }

        string[] headers =
        [
            "عنوان الإعلان", "الشركة", "القطاع", "المسمى المطلوب",
            "المحافظة", "المدينة", "عدد الشواغر", "المرتب من",
            "الباقة", "سعر الباقة",
            "الحالة", "سبب الرفض", "السداد", "المبلغ المدفوع",
            "تاريخ الإرسال", "تاريخ الموافقة", "تاريخ النشر", "تاريخ الانتهاء",
            "آخر ميعاد للسداد", "اتوقف لعدم السداد في",
            "المتقدمين", "اتعملهم مقابلة", "اتعينوا",
            "CVs اتفتحت", "حد الـ CVs",
        ];

        var filters = Describe(("الحالة", ExcelLabels.OfAdStatus(query.Status)), ("مستني السداد", query.AwaitingPaymentOnly == true ? "أيوه" : null), ("البحث", query.Search));
        return await FileAsync(officeId, userId, "الإعلانات الوظيفية", filters, [new ExcelSheet("الإعلانات الوظيفية", headers, rows)], ct);
    }

    // ───────────── الحسابات ─────────────

    public async Task<ServiceResult<ExcelFileDto>> AccountsAsync(
        Guid officeId, Guid userId, AccountsQueryDto query, CancellationToken ct = default)
    {
        var items = await AllPagesAsync(i => { query.PageIndex = i; query.PageSize = PageSize; return accounts.SearchAsync(officeId, query, ct); });
        var summary = await accounts.GetMonthSummaryAsync(officeId, query.Year, query.Month, query.Day, ct);
        if (items is null || !summary.IsSuccess) return ServiceResult<ExcelFileDto>.Invalid("مقدرناش نجهّز الملف، حاول تاني.");

        var rows = items.Select(e => new object?[]
        {
            Egypt(e.PaidAt), ExcelLabels.OfLedgerKind(e.Kind), e.AdKind switch { "Commercial" => "تجاري", "Course" => "كورس", _ => "وظيفة" },
            e.AdTitle, e.EmployerDisplayName,
            e.Kind == AccountsEntryKinds.CvTopUp
                ? (e.ExtraCvCount is { } n ? $"{n} CV زيادة" : $"ترقية لـ {e.PackageName}")
                : e.PackageName,
            e.Amount, e.Currency == "EGP" ? "جنيه" : e.Currency,
            e.RefundPercent is { } pct ? $"{pct:0.##}%" : null,
            e.IsOldPrice ? $"سعر قديم (الحالي {e.CurrentPackagePrice:0.##})" : null,
            e.RecordedByName,
        }).ToList();

        string[] headers = ["التاريخ", "النوع", "النوع (وظيفة / تجاري / كورس)", "الإعلان / الكورس", "الشركة / المعلن / اللي دفع", "الباقة / التفاصيل", "المبلغ", "العملة", "نسبة الاسترداد", "ملاحظة السعر", "سجّلها"];

        var s = summary.Data!;
        var period = s.Day is { } day ? $"{day}/{s.Month}/{s.Year}" : $"{s.Month}/{s.Year}";
        var totals = new ExcelSheet("الإجماليات", ["البند", "القيمة"],
        [
            ["الفترة", period],
            ["إجمالي الداخل", s.TotalIn],
            ["عدد المدفوعات", s.PaymentsCount],
            ["إجمالي المسترد", s.TotalRefunded],
            ["عدد الاستردادات", s.RefundsCount],
            ["الصافي", s.TotalAmount],
        ]);

        var filters = Describe(("الفترة", period), ("الاسم", query.EmployerName));
        return await FileAsync(officeId, userId, "الحسابات", filters, [new ExcelSheet("الحسابات", headers, rows), totals], ct);
    }

    // ───────────── التقارير ─────────────

    public async Task<ServiceResult<ExcelFileDto>> ReportAsync(
        Guid officeId, Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from) return ServiceResult<ExcelFileDto>.Invalid("تاريخ البداية لازم يكون قبل تاريخ النهاية.");
        if (to.DayNumber - from.DayNumber > 366 * 3) return ServiceResult<ExcelFileDto>.Invalid("الفترة طويلة أوي — اختار 3 سنين بالكتير.");

        var start = EgyptTime.ToUtc(from.ToDateTime(TimeOnly.MinValue));
        var end = EgyptTime.ToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));
        bool In(DateTime? at) => at is { } v && v >= start && v < end;

        var seekerApps = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(a => a.OfficeId == officeId, ct: ct);
        var employerApps = await uow.Repository<EmployerOfficeApplication>().ListAsync(a => a.OfficeId == officeId, ct: ct);
        var ads = await uow.Repository<JobAdvertisement>().ListAsync(a => a.OfficeId == officeId, ct: ct);
        var applications = await uow.Repository<JobApplication>().ListAsync(a => a.OfficeId == officeId && a.AppliedAt >= start && a.AppliedAt < end, ct: ct);
        var interviews = await uow.Repository<Interview>().ListAsync(i => i.OfficeId == officeId, ct: ct);
        var hires = await uow.Repository<JobApplication>().ListAsync(a => a.OfficeId == officeId && a.HiredAt >= start && a.HiredAt < end, ct: ct);
        var commercialPublished = await uow.Repository<CommercialAd>().CountAsync(c => c.OfficeId == officeId && c.PublishedAt >= start && c.PublishedAt < end, ct);
        var complaints = await uow.Repository<Complaint>().CountAsync(c => c.OfficeId == officeId && c.CreationDate >= start && c.CreationDate < end, ct);
        var suggestions = await uow.Repository<Suggestion>().CountAsync(s => s.OfficeId == officeId && s.CreationDate >= start && s.CreationDate < end, ct);
        var ledger = await accounts.LoadLedgerAsync(officeId, start, end, ct);

        var totalIn = ledger.Where(e => e.Kind != AccountsEntryKinds.Refund).Sum(e => e.Amount);
        var refunded = Math.Abs(ledger.Where(e => e.Kind == AccountsEntryKinds.Refund).Sum(e => e.Amount));
        var interviewsInRange = interviews.Count(i => In(i.ScheduledAt));
        var applicationsCount = applications.Count(a => a.WithdrawnAt is null);

        var summary = new ExcelSheet("ملخص", ["البند", "العدد / المبلغ"],
        [
            ["الفترة", $"من {from:yyyy-MM-dd} لـ {to:yyyy-MM-dd}"],
            ["طالبي عمل سجّلوا", seekerApps.Count(a => In(a.CreationDate))],
            ["طالبي عمل اتوافق عليهم", seekerApps.Count(a => In(a.ApprovedAt))],
            ["طالبي عمل اتوظّفوا", seekerApps.Count(a => In(a.EmployedAt))],
            ["إجمالي طالبي العمل المتوافق عليهم دلوقتي", seekerApps.Count(a => a.ReviewStatus == JobSeekerReviewStatus.Approved)],
            ["شركات سجّلت", employerApps.Count(a => In(a.CreationDate))],
            ["شركات اتوافق عليها", employerApps.Count(a => In(a.ApprovedAt))],
            ["إعلانات وظايف اتبعتت للمراجعة", ads.Count(a => In(a.SubmittedAt))],
            ["إعلانات وظايف اتنشرت", ads.Count(a => In(a.PublishedAt))],
            ["إعلانات اتوقفت لعدم السداد", ads.Count(a => In(a.StoppedForNonPaymentAt))],
            ["عدد الشواغر في الإعلانات اللي اتنشرت", ads.Where(a => In(a.PublishedAt)).Sum(a => a.VacancyCount)],
            ["تقديمات على الوظايف", applicationsCount],
            ["مقابلات", interviewsInRange],
            ["تعيينات", hires.Count],
            ["نسبة التعيين من التقديمات", applicationsCount == 0 ? "—" : $"{100.0 * hires.Count / applicationsCount:0.#}%"],
            ["إعلانات تجارية اتنشرت", commercialPublished],
            ["شكاوى", complaints],
            ["اقتراحات", suggestions],
            ["إجمالي الداخل (جنيه)", totalIn],
            ["إجمالي المسترد (جنيه)", refunded],
            ["الصافي (جنيه)", totalIn - refunded],
        ]);

        // الإيرادات بالشهر
        var byMonth = ledger
            .Where(e => e.PaidAt.HasValue)
            .GroupBy(e => { var d = EgyptTime.FromUtc(e.PaidAt!.Value); return (d.Year, d.Month); })
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
            .Select(g => new object?[]
            {
                $"{g.Key.Month}/{g.Key.Year}",
                g.Where(e => e.Kind == AccountsEntryKinds.JobAdPayment).Sum(e => e.Amount),
                g.Where(e => e.Kind == AccountsEntryKinds.CommercialAdPayment).Sum(e => e.Amount),
                g.Where(e => e.Kind == AccountsEntryKinds.CvTopUp).Sum(e => e.Amount),
                g.Where(e => e.Kind == AccountsEntryKinds.CoursePayment).Sum(e => e.Amount),
                Math.Abs(g.Where(e => e.Kind == AccountsEntryKinds.Refund).Sum(e => e.Amount)),
                g.Sum(e => e.Amount),
            }).ToList();
        var revenue = new ExcelSheet("الإيرادات بالشهر", ["الشهر", "إعلانات وظايف", "إعلانات تجارية", "CVs زيادة / ترقية", "كورسات", "استردادات", "الصافي"], byMonth);

        // التوظيف بالإعلان — ads that got applications or were published in the period.
        var adsById = ads.ToDictionary(a => a.Id);
        var employerIds = ads.Select(a => a.EmployerId).Distinct().ToList();
        var employerNames = employerIds.Count == 0 ? [] :
            (await uow.Repository<Employer>().ListAsync(e => employerIds.Contains(e.Id), ct: ct)).ToDictionary(e => e.Id, e => e.DisplayName);
        var categoryNames = await CategoryNamesAsync(ads.Where(a => a.CategoryId.HasValue).Select(a => a.CategoryId!.Value), ct);
        var appsByAd = applications.GroupBy(a => a.JobAdvertisementId).ToDictionary(g => g.Key, g => g.ToList());
        var hiresByAd = hires.GroupBy(a => a.JobAdvertisementId).ToDictionary(g => g.Key, g => g.Count());
        var interviewAppIds = interviews.Where(i => In(i.ScheduledAt)).Select(i => i.JobApplicationId).ToHashSet();
        var allAppsForInterviews = interviewAppIds.Count == 0 ? [] :
            (await uow.Repository<JobApplication>().ListAsync(a => interviewAppIds.Contains(a.Id), ct: ct)).GroupBy(a => a.JobAdvertisementId).ToDictionary(g => g.Key, g => g.Count());

        var adRows = ads
            .Where(a => In(a.PublishedAt) || appsByAd.ContainsKey(a.Id) || hiresByAd.ContainsKey(a.Id))
            .OrderByDescending(a => appsByAd.GetValueOrDefault(a.Id)?.Count ?? 0)
            .Select(a =>
            {
                var applied = appsByAd.GetValueOrDefault(a.Id)?.Count(x => x.WithdrawnAt is null) ?? 0;
                var hired = hiresByAd.GetValueOrDefault(a.Id);
                return new object?[]
                {
                    a.Title, employerNames.GetValueOrDefault(a.EmployerId),
                    a.CategoryId is { } c ? categoryNames.GetValueOrDefault(c) : null,
                    ExcelLabels.OfAdStatus(a.Status), Egypt(a.PublishedAt), a.VacancyCount,
                    applied, allAppsForInterviews.GetValueOrDefault(a.Id), hired,
                    applied == 0 ? null : $"{100.0 * hired / applied:0.#}%",
                };
            }).ToList();
        var hiring = new ExcelSheet("التوظيف بالإعلان",
            ["الإعلان", "الشركة", "القطاع", "الحالة", "تاريخ النشر", "الشواغر", "التقديمات", "المقابلات", "التعيينات", "نسبة التعيين"], adRows);

        // الطلب والعرض حسب القطاع
        var approvedSeekerIds = seekerApps.Where(a => a.ReviewStatus == JobSeekerReviewStatus.Approved).Select(a => a.JobSeekerId).ToList();
        var approvedSeekers = approvedSeekerIds.Count == 0 ? [] :
            await uow.Repository<JobSeekerProfile>().ListAsync(p => approvedSeekerIds.Contains(p.Id), ct: ct);
        var allCategoryNames = await CategoryNamesAsync(
            ads.Where(a => a.CategoryId.HasValue).Select(a => a.CategoryId!.Value)
                .Concat(approvedSeekers.Where(p => p.DesiredCategoryId.HasValue).Select(p => p.DesiredCategoryId!.Value)), ct);
        var categoryRows = allCategoryNames
            .Select(kv =>
            {
                var publishedHere = ads.Where(a => a.CategoryId == kv.Key && In(a.PublishedAt)).ToList();
                var appliedHere = applications.Count(x => x.WithdrawnAt is null && adsById.TryGetValue(x.JobAdvertisementId, out var ad) && ad.CategoryId == kv.Key);
                var hiredHere = hires.Count(x => adsById.TryGetValue(x.JobAdvertisementId, out var ad) && ad.CategoryId == kv.Key);
                var seekersHere = approvedSeekers.Count(p => p.DesiredCategoryId == kv.Key);
                return new object?[] { kv.Value, publishedHere.Count, publishedHere.Sum(a => a.VacancyCount), appliedHere, hiredHere, seekersHere };
            })
            .OrderByDescending(r => (int)r[1]! + (int)r[5]!)
            .ToList();
        var sectors = new ExcelSheet("الطلب والعرض بالقطاع",
            ["القطاع", "إعلانات اتنشرت", "الشواغر", "التقديمات", "التعيينات", "طالبي عمل متوافق عليهم في القطاع (دلوقتي)"], categoryRows);

        var fileFilters = $"من {from:yyyy-MM-dd} لـ {to:yyyy-MM-dd}";
        return await FileAsync(officeId, userId, "تقرير المكتب", fileFilters, [summary, revenue, hiring, sectors], ct);
    }

    // ───────────── helpers ─────────────

    private async Task<ServiceResult<ExcelFileDto>> FileAsync(
        Guid officeId, Guid userId, string title, string filters, IReadOnlyList<ExcelSheet> sheets, CancellationToken ct)
    {
        var content = excel.Build(sheets);

        // The files carry personal data (national IDs, phones) — every download is on record.
        await uow.Repository<OfficeDecision>().AddAsync(new OfficeDecision
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            TargetType = OfficeDecisionTargetType.ExcelFile,
            TargetId = Guid.Empty,
            DecisionType = OfficeDecisionType.Downloaded,
            Reason = string.IsNullOrEmpty(filters) ? title : $"{title} — {filters}",
            DecidedBy = userId,
            DecidedAt = DateTime.UtcNow,
        }, ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<ExcelFileDto>.Success(new ExcelFileDto
        {
            Content = content,
            FileName = $"{title} {EgyptTime.Now:yyyy-MM-dd}.xlsx",
        });
    }

    private static async Task<List<T>?> AllPagesAsync<T>(Func<int, Task<ServiceResult<PagedResult<T>>>> page)
    {
        var all = new List<T>();
        for (var i = 0; ; i++)
        {
            var result = await page(i);
            if (!result.IsSuccess || result.Data is null) return null;
            all.AddRange(result.Data.Items);
            if (result.Data.Items.Count == 0 || all.Count >= result.Data.TotalCount) return all;
        }
    }

    private async Task<Dictionary<Guid, string>> CategoryNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] :
            (await uow.Repository<JobCategory>().ListAsync(c => list.Contains(c.Id), ct: ct)).ToDictionary(c => c.Id, c => c.Name);
    }

    private static DateTime? Egypt(DateTime? utc) => utc is { } v ? EgyptTime.FromUtc(v) : null;

    private static int? Age(DateOnly? birth, DateOnly today)
    {
        if (birth is not { } b) return null;
        var age = today.Year - b.Year;
        if (today < b.AddYears(age)) age--;
        return age;
    }

    private static string? Conscription(JobSeekerProfile p)
    {
        if (p.ConscriptionStatus is null) return null;
        var text = ExcelLabels.OfConscription(p.ConscriptionStatus);
        if (p.ConscriptionStatus == ConscriptionStatus.Completed && p.ConscriptionServiceRating is { } r) text += $" — {ExcelLabels.OfConscriptionRating(r)}";
        if (p.ConscriptionStatus == ConscriptionStatus.Exempted && !string.IsNullOrWhiteSpace(p.ConscriptionExemptionReason)) text += $" — {p.ConscriptionExemptionReason}";
        return text;
    }

    private static string? Education(JobSeekerProfile p)
    {
        if (p.EducationLevel is null) return p.Education;
        var parts = new List<string?> { ExcelLabels.OfEducationLevel(p.EducationLevel) };
        switch (p.EducationLevel)
        {
            case EducationLevel.Basic: parts.Add(ExcelLabels.OfEducationDetail(p.BasicEducationStage)); break;
            case EducationLevel.Intermediate: parts.Add(ExcelLabels.OfEducationDetail(p.IntermediateEducationTrack)); break;
            case EducationLevel.PostIntermediate:
                parts.Add(ExcelLabels.OfEducationDetail(p.PostIntermediateType));
                parts.Add(p.PostIntermediateDetail);
                break;
            default:
                parts.Add(p.FacultyName);
                parts.Add(p.Specialization);
                parts.Add(p.University);
                parts.Add(p.GraduationYear?.ToString());
                break;
        }
        return string.Join(" — ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    private static string Describe(params (string Label, string? Value)[] filters) =>
        string.Join("، ", filters.Where(f => !string.IsNullOrWhiteSpace(f.Value)).Select(f => $"{f.Label}: {f.Value}"));
}

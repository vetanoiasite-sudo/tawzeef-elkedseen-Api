namespace Tawzeef.Application.Features.Exports;

/// <summary>The Arabic words the office already sees on its screens, for the Excel files
/// (2026-12-10) — same wording as the frontend's i18n, so a file reads like the page it came from.</summary>
internal static class ExcelLabels
{
    private static readonly Dictionary<string, string> Gender = new() { ["Male"] = "ذكر", ["Female"] = "أنثى" };

    private static readonly Dictionary<string, string> ReviewStatus = new()
    {
        ["Draft"] = "مسودة", ["Submitted"] = "تم الإرسال", ["UnderReview"] = "قيد المراجعة",
        ["Approved"] = "تمت الموافقة", ["Rejected"] = "مرفوض", ["Suspended"] = "موقوف",
    };

    private static readonly Dictionary<string, string> Cooperation = new() { ["Active"] = "نشط", ["Stopped"] = "متوقف" };

    private static readonly Dictionary<string, string> BusinessType = new()
    {
        ["Pharmacy"] = "صيدلية", ["Shop"] = "محل", ["Other"] = "أخرى (شركة، مصنع، ...)",
    };

    private static readonly Dictionary<string, string> SocialStatus = new()
    {
        ["Single"] = "أعزب", ["Married"] = "متزوج", ["MarriedWithDependents"] = "متزوج ويعول",
    };

    private static readonly Dictionary<string, string> Conscription = new()
    {
        ["Completed"] = "أدى الخدمة", ["Exempted"] = "إعفاء", ["Deferred"] = "تأجيل",
    };

    private static readonly Dictionary<string, string> ConscriptionRating = new()
    {
        ["Acceptable"] = "مقبول", ["Good"] = "جيد", ["VeryGood"] = "جيد جدًا", ["Excellent"] = "ممتاز",
    };

    private static readonly Dictionary<string, string> CareerLevel = new()
    {
        ["Student"] = "طالب", ["Experienced"] = "ذو خبرة", ["Manager"] = "مدير",
        ["SeniorManagement"] = "إدارة عليا", ["Unspecified"] = "غير محدد",
    };

    private static readonly Dictionary<string, string> DetailedCareerLevel = new()
    {
        ["Intern"] = "متدرب", ["Junior"] = "حديث التخرج", ["MidLevel"] = "متوسط الخبرة", ["Senior"] = "أول (سنيور)",
        ["TeamLead"] = "قائد فريق", ["SectionHead"] = "رئيس قسم", ["Manager"] = "مدير", ["Consultant"] = "استشاري",
    };

    private static readonly Dictionary<string, string> EducationLevel = new()
    {
        ["Basic"] = "تعليم أساسي", ["Intermediate"] = "تعليم متوسط", ["PostIntermediate"] = "تعليم فوق المتوسط",
        ["Higher"] = "مؤهل عالٍ", ["Postgraduate"] = "دراسات عليا",
    };

    private static readonly Dictionary<string, string> EducationDetail = new()
    {
        ["Primary"] = "ابتدائية", ["Preparatory"] = "إعدادية", ["Secondary"] = "ثانوية",
        ["Industrial"] = "صنايع", ["Commercial"] = "تجاري", ["Agricultural"] = "زراعي", ["Hotel"] = "فندقي",
        ["Diploma5Years"] = "دبلوم 5 سنوات", ["InstituteOrCollege2Years"] = "معهد أو كلية سنتين",
    };

    private static readonly Dictionary<string, string> AdStatus = new()
    {
        ["Draft"] = "مسودة", ["SubmittedForReview"] = "تم الإرسال للمراجعة", ["UnderReview"] = "قيد المراجعة",
        ["Rejected"] = "مرفوض", ["ApprovedAwaitingPayment"] = "متوقف — في انتظار السداد", ["PaymentPending"] = "جاري السداد",
        ["Paid"] = "تم السداد", ["Published"] = "منشور", ["Paused"] = "متوقف مؤقتًا", ["Closed"] = "مغلق",
        ["Expired"] = "منتهي", ["Cancelled"] = "ملغى",
    };

    private static readonly Dictionary<string, string> LedgerKind = new()
    {
        ["JobAdPayment"] = "سداد إعلان وظيفة", ["CommercialAdPayment"] = "سداد إعلان تجاري",
        ["Refund"] = "استرداد", ["CvTopUp"] = "CVs زيادة / ترقية باقة",
        ["CoursePayment"] = "سداد كورس",
    };

    private static string? From(Dictionary<string, string> map, object? value) =>
        value is null ? null : map.GetValueOrDefault(value.ToString()!, value.ToString()!);

    public static string? OfGender(object? v) => From(Gender, v);
    public static string? OfReviewStatus(object? v) => From(ReviewStatus, v);
    public static string? OfCooperation(object? v) => From(Cooperation, v);
    public static string? OfBusinessType(object? v) => From(BusinessType, v);
    public static string? OfSocialStatus(object? v) => From(SocialStatus, v);
    public static string? OfConscription(object? v) => From(Conscription, v);
    public static string? OfConscriptionRating(object? v) => From(ConscriptionRating, v);
    public static string? OfCareerLevel(object? v) => From(CareerLevel, v);
    public static string? OfDetailedCareerLevel(object? v) => From(DetailedCareerLevel, v);
    public static string? OfEducationLevel(object? v) => From(EducationLevel, v);
    public static string? OfEducationDetail(object? v) => From(EducationDetail, v);
    public static string? OfAdStatus(object? v) => From(AdStatus, v);
    public static string? OfLedgerKind(object? v) => From(LedgerKind, v);
}

namespace Tawzeef.Application.Features.Notifications;

/// <summary>2026-12-15 (product owner): every notification email used to have the same subject,
/// "إشعار جديد من توظيف". Now the subject says what it's about — an interview time reads
/// "ميعاد مقابلة", a reminder starts with "تنبيه", and only an event with no subject of its own
/// falls back to "إشعار من توظيف". The in-app notification text is unchanged.</summary>
public static class NotificationEmailSubjects
{
    public const string Default = "إشعار من توظيف";

    private static readonly Dictionary<string, string> Subjects = new()
    {
        // Interviews
        ["Interview.Scheduled"] = "ميعاد مقابلة",
        ["Interview.ReminderDayBefore"] = "تنبيه: ميعاد مقابلة بكرة",
        ["Interview.StatusChanged"] = "تحديث على المقابلة",
        ["Interview.ResultReminder"] = "تنبيه: سجّل نتيجة المقابلة",
        ["Interview.SeekerFeedbackRequest"] = "تنبيه: المقابلة عملت إيه؟",

        // Applications and hiring
        ["JobApplication.Submitted"] = "متقدم جديد على إعلانك",
        ["JobApplication.Withdrawn"] = "متقدم انسحب من إعلانك",
        ["JobApplication.StatusChanged"] = "تحديث على طلب التوظيف",
        ["JobApplication.Hired"] = "تعيين جديد",
        ["JobApplication.PendingReminder"] = "تنبيه: متقدمين مستنيين ردك",
        ["HiringFollowUp.CheckIn"] = "متابعة التوظيف",
        ["HiringFollowUp.EmployerCheckIn"] = "متابعة التوظيف",
        ["HiringFollowUp.Overdue"] = "تنبيه: متابعة توظيف متأخرة",
        ["JobSeekerEmployment.CheckIn"] = "لسه بتدور على شغل؟",
        ["JobSeekerEmployment.Started"] = "باحث عن عمل لقى شغل",
        ["JobSeekerEmployment.LeftJob"] = "باحث عن عمل ساب شغله",

        // Job seeker / company files
        ["JobSeekerDocument.Approved"] = "مستند اتوافق عليه",
        ["JobSeekerDocument.Rejected"] = "مستند اترفض",
        ["EmployerDocument.Approved"] = "مستند اتوافق عليه",
        ["EmployerDocument.Rejected"] = "مستند اترفض",
        ["JobSeekerProfile.Approved"] = "ملفك اتوافق عليه",
        ["JobSeekerProfile.Rejected"] = "ملفك اترفض",
        ["JobSeekerProfile.Suspended"] = "حسابك اتوقف",
        ["JobSeekerProfile.Reinstated"] = "حسابك رجع يشتغل",
        ["EmployerProfile.Approved"] = "ملف شركتك اتوافق عليه",
        ["EmployerProfile.Rejected"] = "ملف شركتك اترفض",
        ["EmployerProfile.DocumentsRequired"] = "تنبيه: مستندات مطلوبة",
        ["EmployerProfile.MissingData"] = "تنبيه: بيانات شركتك ناقصة",
        ["EmployerCooperation.Stopped"] = "إيقاف التعاون مع المكتب",
        ["EmployerCooperation.Resumed"] = "التعاون مع المكتب رجع",
        ["JobSeeker.Submitted"] = "باحث عن عمل جديد للمراجعة",
        ["JobSeeker.ReSubmitted"] = "ملف باحث اتعدّل ومحتاج مراجعة",
        ["Employer.Submitted"] = "صاحب عمل جديد للمراجعة",
        ["Employer.ReSubmitted"] = "ملف شركة اتعدّل ومحتاج مراجعة",

        // Job ads
        ["JobAdvertisement.Submitted"] = "إعلان وظيفي جديد للمراجعة",
        ["JobAdvertisement.ReSubmitted"] = "إعلان وظيفي اتعدّل ومحتاج مراجعة",
        ["JobAdvertisement.Approved"] = "إعلانك اتنشر",
        ["JobAdvertisement.Rejected"] = "إعلانك اترفض",
        ["JobAdvertisement.Published"] = "تأكيد سداد الإعلان",
        ["JobAdvertisement.Refunded"] = "استرداد مبلغ الإعلان",
        ["JobAdvertisement.PaymentDueSoon"] = "تنبيه: سداد الإعلان",
        ["JobAdvertisement.StoppedUnpaid"] = "إعلان اتوقف لعدم السداد",
        ["JobAdvertisement.ExpiringSoon"] = "تنبيه: إعلانك قرب ينتهي",
        ["JobAdvertisement.NewInCategory"] = "وظيفة جديدة مناسبة ليك",
        ["JobAdvertisement.CvTopUpRequested"] = "طلب زيادة CVs",
        ["JobAdvertisement.CvTopUpPaid"] = "تأكيد سداد زيادة الـ CVs",
        ["JobAdvertisement.CvTopUpRejected"] = "طلب زيادة الـ CVs اترفض",

        // Commercial ads
        ["CommercialAd.Submitted"] = "إعلان تجاري جديد للمراجعة",
        ["CommercialAd.Approved"] = "إعلانك التجاري اتوافق عليه",
        ["CommercialAd.Rejected"] = "إعلانك التجاري اترفض",
        ["CommercialAd.Published"] = "إعلانك التجاري اتنشر",
        ["CommercialAd.Refunded"] = "استرداد مبلغ الإعلان التجاري",

        // Complaints, suggestions, office
        ["Complaint.ThresholdReached"] = "تنبيه: شكاوى محتاجة قرار",
        ["Complaint.Resolved"] = "رد على شكوتك",
        ["Complaint.Rejected"] = "رد على شكوتك",
        ["Suggestion.Submitted"] = "اقتراح جديد",
        ["Suggestion.Responded"] = "رد على اقتراحك",
        ["OfficeReview.PendingBacklog"] = "تنبيه: حاجات مستنية مراجعة",
        ["OfficeAccounts.MonthlyReview"] = "تنبيه: مراجعة حسابات الشهر",
        ["OfficeCourse.Published"] = "كورس جديد",
    };

    /// <summary>The subject for an event; a data-entry staff copy ("DataEntry." + the worker's
    /// event) says it's about a worker.</summary>
    public static string For(string eventType)
    {
        const string dataEntryPrefix = "DataEntry.";
        if (eventType.StartsWith(dataEntryPrefix, StringComparison.Ordinal))
        {
            var inner = eventType[dataEntryPrefix.Length..];
            return Subjects.TryGetValue(inner, out var workerSubject)
                ? $"عامل داتا إنتري: {workerSubject}"
                : "تحديث على عامل داتا إنتري";
        }

        return Subjects.TryGetValue(eventType, out var subject) ? subject : Default;
    }
}

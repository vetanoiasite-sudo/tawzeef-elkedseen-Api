namespace Tawzeef.Domain.Common;

public sealed record OfficeRoleTemplate(string Code, string Name, string Duties, IReadOnlyList<string> PermissionCodes);

/// <summary>The office's fixed staff roles (confirmed 2026-12-08 by the product owner). A staff
/// member can hold several templates (StaffRoleAssignment) plus individual extra permissions
/// (StaffPermissionGrant); their effective permissions are the union (EffectivePermissions). This
/// is the single place a template's permissions are defined — never copy a list elsewhere.
/// مدير الخدمة is not a template: it's OfficeRole.OfficeAdmin, which holds everything.
/// El-Kedseen 2026-12-10: مسئول الكورسات and محاسب الكورسات added with the office courses (the
/// accountant records course money received outside the platform).</summary>
public static class OfficeRoleTemplates
{
    public const string Father = "Father";
    public const string AccountsAuditor = "AccountsAuditor";
    public const string Accountant = "Accountant";
    public const string EmployersReviewer = "EmployersReviewer";
    public const string JobSeekersReviewer = "JobSeekersReviewer";
    public const string JobAdsOfficer = "JobAdsOfficer";
    public const string CommercialAdsOfficer = "CommercialAdsOfficer";
    public const string DataEntry = "DataEntry";
    public const string PermissionsManager = "PermissionsManager";
    public const string CoursesOfficer = "CoursesOfficer";
    public const string CoursesAccountant = "CoursesAccountant";

    public static readonly IReadOnlyList<OfficeRoleTemplate> All =
    [
        new(Father, "أبونا",
            "مطّلع على كل حاجة في المكتب: طالبي العمل والشركات ومستنداتهم، الإعلانات الوظيفية والتجارية، المتقدمين والمقابلات، المتابعات، الشكاوى والمقترحات، الحسابات المالية، الباقات، الكورسات ومدفوعاتها، سجل العمليات والتقارير، والموظفين وصلاحياتهم — من غير أي إضافة أو تعديل.",
            [
                "offices.view", "officeusers.view", "auditlogs.view", "reports.view", "officecourses.view", "officecoursepayments.view",
                "jobseekers.view", "jobseekers.viewdocuments", "hiringfollowupreports.view",
                "employers.view", "employers.viewdocuments",
                "jobadvertisements.review", "jobapplications.view", "interviews.view", "jobadvertisementpackages.view",
                "commercialads.review", "commercialadpackages.view",
                "advertisementpayments.view",
                "complaints.view", "suggestions.view",
                "dataentry.view",
            ]),
        new(AccountsAuditor, "مراجع الحسابات",
            "يراجع كل الفلوس الداخلة والخارجة من المكتب: مدفوعات الإعلانات الوظيفية والتجارية والكورسات والاستردادات والإيصالات — عرض بس من غير تعديل.",
            ["advertisementpayments.view", "officecoursepayments.view"]),
        new(Accountant, "المحاسب",
            "يأكّد استلام فلوس كل الإعلانات (الوظيفية والتجارية) ويرفع الإيصال، ويتابع جدول الحسابات المالية اليومي والشهري، ويراجع الاستردادات اللي اتعملت.",
            [
                "advertisementpayments.view", "advertisementpayments.record",
                "jobadvertisements.review", "commercialads.review",
                "jobadvertisementpackages.view", "commercialadpackages.view",
            ]),
        new(EmployersReviewer, "مسئول مراجعة وقبول الشركات",
            "يراجع بيانات ومستندات الشركات وأصحاب العمل ويعدّلها، يقبل أو يرفض، يوقف التعاون مع شركة أو يرجّعه، ويفرز ويحل الشكاوى.",
            [
                "employers.view", "employers.viewdocuments", "employers.review", "employers.approve", "employers.reject",
                "employers.suspend", "employers.reinstate",
                "complaints.view", "complaints.triage", "complaints.resolve",
            ]),
        new(JobSeekersReviewer, "مسئول مراجعة وقبول طالبي العمل",
            "يراجع بيانات ومستندات طالبي العمل، يقبل أو يرفض، يوقف الحساب أو يرجّعه، يتابع المتوظفين ومتابعات ما بعد التعيين، ويفرز ويحل الشكاوى.",
            [
                "jobseekers.view", "jobseekers.viewdocuments", "jobseekers.review", "jobseekers.approve", "jobseekers.reject",
                "jobseekers.suspend", "jobseekers.reinstate", "hiringfollowupreports.view",
                "complaints.view", "complaints.triage", "complaints.resolve",
            ]),
        new(JobAdsOfficer, "مسئول الإعلانات الوظيفية",
            "يراجع الإعلانات الوظيفية ويعدّلها ويحدد قطاعها، يوافق أو يرفض أو يوقف، يتابع المتقدمين والمقابلات، يعدّل أسعار باقات الإعلانات الوظيفية، ويعمل استرداد لفلوس الإعلان الوظيفي.",
            [
                "jobadvertisements.review", "jobadvertisements.edit", "jobadvertisements.approve", "jobadvertisements.reject",
                "jobadvertisements.pause", "jobadvertisements.refund",
                "jobapplications.view", "interviews.view",
                "jobadvertisementpackages.view", "jobadvertisementpackages.manage",
            ]),
        new(CommercialAdsOfficer, "مسئول الإعلانات التجارية",
            "يراجع الإعلانات التجارية، يوافق أو يرفض أو يوقف، يعدّل أسعار باقات الإعلانات التجارية، ويعمل استرداد لفلوس الإعلان التجاري.",
            [
                "commercialads.review", "commercialads.approve", "commercialads.reject", "commercialads.pause", "commercialads.refund",
                "commercialadpackages.view", "commercialadpackages.manage",
            ]),
        new(DataEntry, "داتا إنتري",
            "يسجّل طالبي العمل اللي مش بيعرفوا يعملوا حساب بنفسهم (عمال وغيرهم) بكل بياناتهم ومستنداتهم، يتابعهم ويستلم إشعاراتهم، ويقدّم لهم على الوظايف المناسبة.",
            ["dataentry.view", "dataentry.create", "dataentry.edit", "dataentry.apply"]),
        new(PermissionsManager, "مسئول الصلاحيات",
            "يدعو موظفين جداد ويحدد أدوارهم وصلاحياتهم ويوقف حساب موظف — للموظفين بس: ميعدّلش صلاحياته هو، وميلمسش مدير الخدمة ولا أبونا، وميدّيش حد دور مسئول الصلاحيات.",
            ["officeusers.view", "officeusers.invite", "officeusers.edit", "officeusers.deactivate"]),
        new(CoursesOfficer, "مسئول الكورسات",
            "ينزّل كورسات المكتب بكل تفاصيلها وصورها، ومعاها رقم التواصل أو لينك فورم التسجيل، ويعدّلها وينشرها أو يوقفها أو يلغيها.",
            ["officecourses.view", "officecourses.manage"]),
        new(CoursesAccountant, "محاسب الكورسات",
            "يسجّل الفلوس اللي دخلت من كل كورس (مين دفع، المبلغ، التاريخ، صورة الإيصال) والاستردادات، وبتظهر في الحسابات المالية والتقارير.",
            ["officecourses.view", "officecoursepayments.view", "officecoursepayments.record"]),
    ];

    public static OfficeRoleTemplate? Find(string code) => All.FirstOrDefault(t => t.Code == code);

    /// <summary>Templates only مدير الخدمة may hand out — مسئول الصلاحيات can't make another
    /// permissions manager, and can't create an أبونا (who they then couldn't touch).</summary>
    public static readonly string[] ManagerOnlyTemplates = [PermissionsManager, Father];
}

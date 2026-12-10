namespace Tawzeef.Domain.Common;

public sealed record PermissionSeed(string Code, string Module, string Action, string? Description = null);

public sealed record StaffPermissionLabel(string Code, string Group, string Label);

/// <summary>
/// The seeded permission catalogue — RBAC_PERMISSIONS.md §2. Seeded into
/// <see cref="Tawzeef.Domain.Entities.Offices.PermissionDefinition"/> by the
/// infrastructure's DbInitializer; never edited at runtime.
/// </summary>
public static class PermissionCatalogue
{
    private static readonly (string Module, string[] Actions)[] ModuleActions =
    [
        ("offices", ["view", "create", "edit", "deactivate"]),
        ("officeusers", ["view", "invite", "edit", "deactivate"]),
        // Own personal profile (name/photo) — every active office member, any role, no grant
        // needed (PermissionChecker.UniversalOfficeMemberPermissions). Confirmed 2026-11-29.
        ("officeuserprofile", ["view", "edit"]),
        ("jobseekers", ["view", "viewown", "viewdocuments", "editown", "uploaddocuments", "submit", "review", "approve", "reject", "suspend", "reinstate", "respondemployed"]),
        // 2026-12-08: viewoffices (the company's office list/status — staff need it to post ads)
        // and managestaff (invite/stop company staff — owner only) for employer staff accounts.
        ("employers", ["view", "viewown", "viewdocuments", "editown", "uploaddocuments", "submit", "review", "approve", "reject", "suspend", "reinstate", "viewoffices", "managestaff"]),
        ("jobadvertisements", ["view", "create", "edit", "submit", "review", "approve", "reject", "publish", "pause", "close", "renew", "refund"]),
        // 2026-12-08: view split from manage so a read-only role (أبونا, المحاسب) sees prices
        // without being able to change them.
        ("jobadvertisementpackages", ["view", "manage"]),
        // peppy-greeting-lighthouse.md's plan — office review queue actions share this module with
        // an Advertiser's own self-service verbs (view/create/editown/submit), same convention as
        // jobadvertisements above.
        ("commercialads", ["view", "create", "editown", "submit", "review", "approve", "reject", "publish", "pause", "refund"]),
        ("commercialadpackages", ["view", "manage"]),
        // Refunds are per ad type now (jobadvertisements.refund / commercialads.refund) — the
        // unused advertisementpayments.refund is gone (confirmed 2026-12-08).
        ("advertisementpayments", ["view", "record"]),
        // Office staff registering illiterate job seekers on their behalf (confirmed 2026-12-08).
        ("dataentry", ["view", "create", "edit", "apply"]),
        ("jobapplications", ["view", "viewown", "create", "withdraw", "updateoutcome"]),
        // ^ unchanged — already had the exact action lists job advertisements/applications need.
        ("applicantdata", ["viewgated"]),
        ("interviews", ["view", "schedule", "edit", "respondfeedback"]),
        ("interviewreports", ["view", "create"]),
        ("hiringfollowupreports", ["view", "create", "respondown", "respondemployer"]),
        ("applicantevaluationreports", ["view", "create"]),
        ("complaints", ["view", "viewown", "create", "triage", "resolve", "decide"]),
        ("suggestions", ["view", "viewown", "create", "respond"]),
        ("officedecisions", ["view", "create"]),
        ("notifications", ["viewown"]),
        ("auditlogs", ["view"]),
        // 2026-12-10: the office's "التقارير" page (period summary as Excel) — مدير الخدمة and أبونا.
        ("reports", ["view"]),
        // El-Kedseen 2026-12-10: the office's public courses (OfficeCourse) — مسئول الكورسات manages.
        ("officecourses", ["view", "manage"]),
        // El-Kedseen 2026-12-10: money received for courses (OfficeCoursePayment) — محاسب الكورسات.
        ("officecoursepayments", ["view", "record"]),
        ("dashboards", ["view"]),
        ("platformsettings", ["view", "edit"]),
        // Job seeker's own course history — self-service only, never a StaffPermissionGrant
        // (PermissionChecker.JobSeekerOwnPermissions grants it directly, same as jobseekers.*'s
        // own-verbs). Replaces the earlier office-authored "courses" concept entirely (2026-11-25).
        ("jobseekercourses", ["view", "create", "edit", "delete"]),
        // Job seeker's own language proficiencies (خطوات التسجيل لطالب العمل.docx item 12) — same
        // self-service-only convention as jobseekercourses above.
        ("jobseekerlanguages", ["view", "create", "edit", "delete"]),
        // Job seeker's own work experience history — same self-service-only convention as
        // jobseekercourses/jobseekerlanguages above.
        ("jobseekerexperiences", ["view", "create", "edit", "delete"]),
    ];

    public static IReadOnlyList<PermissionSeed> All { get; } =
        ModuleActions
            .SelectMany(m => m.Actions.Select(a => new PermissionSeed($"{m.Module}.{a}", m.Module, a)))
            .ToList();

    /// <summary>Never grantable to OfficeStaff — only مدير الخدمة (OfficeAdmin) holds these.
    /// Confirmed 2026-12-08: the final complaint decision, answering suggestions, the office's own
    /// settings and office decisions stay with مدير الخدمة; suspend/reinstate moved to the
    /// reviewer templates and officeusers.* to مسئول الصلاحيات (OfficeRoleTemplates).</summary>
    public static readonly string[] OfficeAdminOnly =
    [
        "complaints.decide", "suggestions.respond", "offices.edit", "officedecisions.create",
    ];

    /// <summary>The permission manager may never hand these out (2026-12-08) — they are the
    /// permission-management powers themselves (OfficeUserService enforces it).</summary>
    public static readonly string[] PermissionManagementCodes =
    [
        "officeusers.view", "officeusers.invite", "officeusers.edit", "officeusers.deactivate",
    ];

    /// <summary>Every code an office staff member can be given, in display order, with its Arabic
    /// label and group — the single source the staff-permissions screen and "صلاحياتي" read
    /// (api/office-users/catalogue). A code missing here can't be granted.</summary>
    public static readonly IReadOnlyList<StaffPermissionLabel> StaffGrantable =
    [
        new("jobseekers.view", "طالبي العمل", "عرض طالبي العمل"),
        new("jobseekers.viewdocuments", "طالبي العمل", "عرض مستندات وصور طالبي العمل"),
        new("jobseekers.review", "طالبي العمل", "مراجعة مستندات طالبي العمل"),
        new("jobseekers.approve", "طالبي العمل", "قبول طالب عمل"),
        new("jobseekers.reject", "طالبي العمل", "رفض طالب عمل"),
        new("jobseekers.suspend", "طالبي العمل", "إيقاف حساب طالب عمل"),
        new("jobseekers.reinstate", "طالبي العمل", "إرجاع حساب طالب عمل"),
        new("hiringfollowupreports.view", "طالبي العمل", "متابعات ما بعد التعيين"),

        new("employers.view", "الشركات", "عرض الشركات"),
        new("employers.viewdocuments", "الشركات", "عرض مستندات الشركات"),
        new("employers.review", "الشركات", "مراجعة وتعديل بيانات ومستندات الشركات"),
        new("employers.approve", "الشركات", "قبول شركة"),
        new("employers.reject", "الشركات", "رفض شركة"),
        new("employers.suspend", "الشركات", "وقف التعاون مع شركة"),
        new("employers.reinstate", "الشركات", "إرجاع التعاون مع شركة"),

        new("jobadvertisements.review", "الإعلانات الوظيفية", "عرض الإعلانات الوظيفية"),
        new("jobadvertisements.edit", "الإعلانات الوظيفية", "تعديل إعلان وظيفي"),
        new("jobadvertisements.approve", "الإعلانات الوظيفية", "الموافقة على إعلان وظيفي وتحديد القطاع"),
        new("jobadvertisements.reject", "الإعلانات الوظيفية", "رفض إعلان وظيفي"),
        new("jobadvertisements.pause", "الإعلانات الوظيفية", "إيقاف وإعادة تشغيل إعلان وظيفي"),
        new("jobadvertisements.refund", "الإعلانات الوظيفية", "استرداد فلوس إعلان وظيفي"),
        new("jobapplications.view", "الإعلانات الوظيفية", "عرض المتقدمين على الإعلانات"),
        new("interviews.view", "الإعلانات الوظيفية", "عرض الطلبات والمقابلات"),
        new("jobadvertisementpackages.view", "الإعلانات الوظيفية", "عرض باقات الإعلانات الوظيفية"),
        new("jobadvertisementpackages.manage", "الإعلانات الوظيفية", "تعديل أسعار باقات الإعلانات الوظيفية"),

        new("commercialads.review", "الإعلانات التجارية", "عرض الإعلانات التجارية"),
        new("commercialads.approve", "الإعلانات التجارية", "الموافقة على إعلان تجاري"),
        new("commercialads.reject", "الإعلانات التجارية", "رفض إعلان تجاري"),
        new("commercialads.pause", "الإعلانات التجارية", "إيقاف وإعادة تشغيل إعلان تجاري"),
        new("commercialads.refund", "الإعلانات التجارية", "استرداد فلوس إعلان تجاري"),
        new("commercialadpackages.view", "الإعلانات التجارية", "عرض باقات الإعلانات التجارية"),
        new("commercialadpackages.manage", "الإعلانات التجارية", "تعديل أسعار باقات الإعلانات التجارية"),

        new("advertisementpayments.view", "الحسابات المالية", "عرض الحسابات المالية والإيصالات"),
        new("advertisementpayments.record", "الحسابات المالية", "تأكيد استلام فلوس الإعلانات"),

        new("complaints.view", "الشكاوى والمقترحات", "عرض الشكاوى"),
        new("complaints.triage", "الشكاوى والمقترحات", "فرز الشكاوى"),
        new("complaints.resolve", "الشكاوى والمقترحات", "حل الشكاوى"),
        new("suggestions.view", "الشكاوى والمقترحات", "عرض المقترحات"),

        new("dataentry.view", "الداتا إنتري", "عرض العمال المسجلين من المكتب"),
        new("dataentry.create", "الداتا إنتري", "تسجيل عامل جديد"),
        new("dataentry.edit", "الداتا إنتري", "تعديل بيانات ومستندات العمال"),
        new("dataentry.apply", "الداتا إنتري", "التقديم على الوظائف بالنيابة عن العمال"),

        new("officeusers.view", "الموظفين والصلاحيات", "عرض الموظفين وصلاحياتهم"),
        new("officeusers.invite", "الموظفين والصلاحيات", "دعوة موظف جديد"),
        new("officeusers.edit", "الموظفين والصلاحيات", "تعديل صلاحيات الموظفين"),
        new("officeusers.deactivate", "الموظفين والصلاحيات", "إيقاف حساب موظف"),

        new("offices.view", "المكتب", "عرض بيانات المكتب"),
        new("auditlogs.view", "المكتب", "عرض سجل العمليات"),
        new("reports.view", "المكتب", "عرض وتنزيل التقارير"),
        new("officecourses.view", "الكورسات", "عرض كورسات المكتب في شاشة المكتب"),
        new("officecourses.manage", "الكورسات", "إضافة الكورسات وتعديلها ونشرها وإلغاؤها"),
        new("officecoursepayments.view", "الكورسات", "عرض مدفوعات الكورسات"),
        new("officecoursepayments.record", "الكورسات", "تسجيل مدفوعات واستردادات الكورسات"),
    ];

    /// <summary>Every active office member holds these from membership alone, any role, no
    /// StaffPermissionGrant row needed. Single source of truth for both
    /// Tawzeef.Infrastructure.Authorization.PermissionChecker (what the backend actually allows)
    /// and AuthService.ResolvePermissionCodesAsync (what the login response's permissionCodes —
    /// the frontend's own nav/route gating — tells the client it's allowed). The two drifted once
    /// already (officeuserprofile.*, confirmed 2026-11-29) from being hand-duplicated in each
    /// place; reference this constant instead of retyping the list.</summary>
    public static readonly string[] UniversalOfficeMemberPermissions =
    [
        "notifications.viewown", "dashboards.view", "officeuserprofile.view", "officeuserprofile.edit",
    ];
}

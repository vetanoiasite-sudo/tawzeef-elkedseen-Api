using Tawzeef.Domain.Common;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

/// <summary>Confirmed 2026-12-08 (product owner): what a job seeker must fill in before an office
/// receives the profile — the same list the registration wizard and the profile form require.
/// Skills, career summary, languages, experiences and courses stay optional (the forms only warn).
/// Checked when the profile is sent for review (by the seeker, by data-entry staff for a worker,
/// or automatically at the end of registration) — not on every save, because the wizard saves in
/// stages.</summary>
public static class JobSeekerRequiredFields
{
    /// <summary>Arabic names of every required field still empty, in form order (empty list = complete).</summary>
    public static List<string> Missing(JobSeekerProfile p, string? desiredCategoryName)
    {
        var missing = new List<string>();
        void Need(bool present, string name) { if (!present) missing.Add(name); }
        static bool Has(string? s) => !string.IsNullOrWhiteSpace(s);

        // A worker registered by office data entry may have no email of their own — their mail
        // goes to the office's data-entry staff instead (2026-12-08 data-entry design).
        if (p.EnteredByOfficeId is null) Need(Has(p.Email), "البريد الإلكتروني");
        Need(p.Gender is not null, "النوع");
        Need(p.DateOfBirth is not null, "تاريخ الميلاد");
        Need(p.SocialStatus is not null, "الحالة الاجتماعية");
        Need(Has(p.Governorate), "المحافظة");
        Need(Has(p.City), "المدينة");
        Need(Has(p.Address), "العنوان");

        if (p.Gender == Gender.Male)
        {
            Need(p.ConscriptionStatus is not null, "الموقف من التجنيد");
            if (p.ConscriptionStatus == ConscriptionStatus.Completed)
                Need(p.ConscriptionServiceRating is not null, "تقدير الخدمة العسكرية");
            if (p.ConscriptionStatus == ConscriptionStatus.Exempted)
                Need(Has(p.ConscriptionExemptionReason), "سبب الإعفاء");
        }

        Need(p.DesiredCategoryId is not null, "القطاع الوظيفي");
        Need(Has(p.JobTitle), "المسمى الوظيفي");
        Need(p.CareerLevel is not null, "المستوى الوظيفي");
        if (desiredCategoryName == JobCategorySeed.EngineeringCategoryName)
            Need(p.DetailedCareerLevel is not null, "التدرج الوظيفي التفصيلي");

        Need(p.EducationLevel is not null, "المستوى التعليمي");
        switch (p.EducationLevel)
        {
            case EducationLevel.Basic:
                Need(p.BasicEducationStage is not null, "المرحلة التعليمية");
                break;
            case EducationLevel.Intermediate:
                Need(p.IntermediateEducationTrack is not null, "تخصص التعليم المتوسط");
                break;
            case EducationLevel.PostIntermediate:
                Need(p.PostIntermediateType is not null, "نوع التعليم فوق المتوسط");
                Need(Has(p.PostIntermediateDetail),
                    p.PostIntermediateType == PostIntermediateType.InstituteOrCollege2Years ? "مكان المعهد/الكلية" : "نوع الدبلوم");
                break;
            case EducationLevel.Higher:
            case EducationLevel.Postgraduate:
                Need(Has(p.FacultyName), "الكلية");
                Need(Has(p.Specialization), "التخصص");
                Need(Has(p.University), "الجامعة");
                Need(p.GraduationYear is not null, "سنة التخرج");
                break;
        }
        return missing;
    }

    public static string Message(List<string> missing) =>
        $"لسه في بيانات ناقصة لازم تتكمّل قبل الإرسال للمكتب: {string.Join("، ", missing)}.";
}

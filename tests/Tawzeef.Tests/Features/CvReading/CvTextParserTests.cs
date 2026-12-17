using Tawzeef.Application.Features.CvReading;

namespace Tawzeef.Tests.Features.CvReading;

/// <summary>Confirmed 2026-12-16: only the sure fields come out of a CV's OCR text. The texts below
/// are what OCR.space returned for the made-up sample CVs in the trial.</summary>
public class CvTextParserTests
{
    private const string ArabicCv = "مريم سامي عزيز\nمحاسبة\n\n### البيانات الشخصية\nتاريخ الميلاد: 15 مارس 1998\nالعنوان: 12 شارع جمال عبد الناصر، سيدي بشر، الإسكندرية\nالموبايل: 01001234567\nالحالة الاجتماعية: آنسة\n\n### المؤهل الدراسي\nبكالوريوس التجارة، شعبة المحاسبة، جامعة الإسكندرية، دفعة 2020، تقدير جيد جداً\n\n### الخبرات العملية\nمحاسبة في شركة النور للتجارة من يناير 2021 حتى الآن\nمراجعة الفواتير وإعداد التقارير الشهرية ومتابعة حسابات العملاء\n\n### المهارات\nإجادة الحاسب الآلي، العمل ضمن فريق، الالتزام بالمواعيد";

    private const string MixedCv = "بيتر ماجد فهيم\nSoftware Engineer مهندس برمجيات\n\nبيانات التواصل\nالموبايل: 01229876543\nEmail: peter.maged@example.com\nالعنوان: 5 شارع المعهد الديني، كليوباترا، الإسكندرية\n\nالمؤهل الدراسي\nبكالوريوس الحاسبات والمعلومات، جامعة الإسكندرية، 2019\n\nالخبرات\nتطوير خدمات Backend Developer في شركة تك سوليوشنز من 2020 إلى 2024\nASP.NET Core وقواعد بيانات SQL Server\n\nالمهارات واللغات\nC#, JavaScript, React, Git\nاللغة الإنجليزية: جيد جدا";

    private const string EnglishCv = "John Michael Carter\nSenior Accountant\n\nContact\nPhone: +20 100 123 4567\nEmail: john.carter@example.com\nAddress: 22 Fouad Street, Alexandria, Egypt\n\nEducation\nB.Com in Accounting, Alexandria University, 2016, Very Good\n\nExperience\nSenior Accountant, Delta Trading Co., Jan 2020 - Present\nPrepared monthly financial statements and reconciled bank accounts.\nAccountant, Nile Logistics, Jun 2016 - Dec 2019\n\nSkills\nMicrosoft Excel, SAP, QuickBooks, IFRS, Teamwork\n\nLanguages\nArabic: Native | English: Fluent";

    [Fact]
    public void ArabicCv_SureFieldsAreFilled()
    {
        var r = CvTextParser.Parse(ArabicCv);
        Assert.Equal("01001234567", r.MobileNumber);
        Assert.Equal("1998-03-15", r.DateOfBirth);
        Assert.Equal("12 شارع جمال عبد الناصر، سيدي بشر، الإسكندرية", r.Address);
        Assert.Equal("إجادة الحاسب الآلي، العمل ضمن فريق، الالتزام بالمواعيد", r.Skills);
        Assert.Null(r.Email);
        Assert.Contains("بكالوريوس التجارة", r.Text);
    }

    [Fact]
    public void MixedCv_LanguageLineIsNotASkill()
    {
        var r = CvTextParser.Parse(MixedCv);
        Assert.Equal("01229876543", r.MobileNumber);
        Assert.Equal("peter.maged@example.com", r.Email);
        Assert.Equal("5 شارع المعهد الديني، كليوباترا، الإسكندرية", r.Address);
        Assert.Equal("C#, JavaScript, React, Git", r.Skills);
        Assert.Null(r.DateOfBirth);
    }

    [Fact]
    public void EnglishCv_InternationalMobileAndSkillsSection()
    {
        var r = CvTextParser.Parse(EnglishCv);
        Assert.Equal("01001234567", r.MobileNumber);
        Assert.Equal("john.carter@example.com", r.Email);
        Assert.Equal("22 Fouad Street, Alexandria, Egypt", r.Address);
        Assert.Equal("Microsoft Excel, SAP, QuickBooks, IFRS, Teamwork", r.Skills);
    }

    [Theory]
    [InlineData("تاريخ الميلاد: ١٥/٣/١٩٩٨", "1998-03-15")]
    [InlineData("Date of Birth: 1996-07-02", "1996-07-02")]
    [InlineData("Date of birth: March 5, 1990", "1990-03-05")]
    [InlineData("مواليد 3 أكتوبر 2001", "2001-10-03")]
    [InlineData("تاريخ الميلاد:\n20-11-1985", "1985-11-20")]
    [InlineData("تاريخ الميلاد: 31/2/1998", null)]
    [InlineData("تاريخ الميلاد: 1/1/2024", null)]
    [InlineData("التخرج: 15 مارس 1998", null)]
    public void BirthDate_OnlyWhenLabelledAndBelievable(string text, string? expected)
        => Assert.Equal(expected, CvTextParser.Parse(text).DateOfBirth);

    [Theory]
    [InlineData("الموبايل: ٠١٠٠ ١٢٣ ٤٥٦٧", "01001234567")]
    [InlineData("Mobile: 0020 115 555 1234", "01155551234")]
    [InlineData("تليفون المنزل: 0235551234", null)]
    [InlineData("الرقم القومي: 29803150201234", null)]
    public void Mobile_OnlyEgyptianMobiles(string text, string? expected)
        => Assert.Equal(expected, CvTextParser.Parse(text).MobileNumber);

    // ───── 2026-12-17: everything the rules can find ─────

    private static readonly Guid Accounting = Guid.NewGuid();
    private static readonly Guid Engineering = Guid.NewGuid();
    private static readonly CvLookups Lookups = new(
        [
            new CvPlace("القاهرة", ["مدينة نصر", "المعادي"]),
            new CvPlace("الإسكندرية", ["سيدي بشر", "المنتزه", "سموحة"]),
            new CvPlace("الجيزة", ["الدقي", "الهرم"]),
        ],
        [
            new CvJobTitle(Accounting, "محاسب"),
            new CvJobTitle(Accounting, "محاسب عام"),
            new CvJobTitle(Engineering, "مهندس مدني"),
            new CvJobTitle(Engineering, "مهندس برمجيات"),
        ]);

    [Fact]
    public void ArabicCv_EverythingFound()
    {
        var r = CvTextParser.Parse(ArabicCv, Lookups);
        Assert.Equal("مريم سامي عزيز", r.FullName);
        Assert.Equal("Single", r.SocialStatus);
        Assert.Equal("الإسكندرية", r.Governorate);
        Assert.Equal("سيدي بشر", r.City);
        Assert.Equal("محاسب", r.JobTitle);
        Assert.Equal(Accounting, r.JobTitleCategoryId);
        Assert.Equal("Higher", r.EducationLevel);
        Assert.Equal("التجارة", r.FacultyName);
        Assert.Equal("المحاسبة", r.Specialization);
        Assert.Equal("جامعة الإسكندرية", r.University);
        Assert.Equal(2020, r.GraduationYear);
        Assert.True(r.HasComputerSkills);
        Assert.Equal("Experienced", r.CareerLevel);

        var job = Assert.Single(r.Experiences);
        Assert.Equal("محاسبة", job.JobTitle);
        Assert.Equal("شركة النور للتجارة", job.CompanyName);
        Assert.Equal("2021-01-01", job.StartDate);
        Assert.True(job.IsCurrent);
        Assert.Null(job.EndDate);
        Assert.Equal("مراجعة الفواتير وإعداد التقارير الشهرية ومتابعة حسابات العملاء", job.Responsibilities);
    }

    [Fact]
    public void MixedCv_ExperienceLanguageAndEducation()
    {
        var r = CvTextParser.Parse(MixedCv, Lookups);
        Assert.Equal("بيتر ماجد فهيم", r.FullName);
        Assert.Equal("مهندس برمجيات", r.JobTitle);
        Assert.Equal("الحاسبات والمعلومات", r.FacultyName);
        Assert.Equal("جامعة الإسكندرية", r.University);
        Assert.Equal(2019, r.GraduationYear);
        Assert.Equal("الإسكندرية", r.Governorate);

        var job = Assert.Single(r.Experiences);
        Assert.Equal("تطوير خدمات Backend Developer", job.JobTitle);
        Assert.Equal("شركة تك سوليوشنز", job.CompanyName);
        Assert.Equal("2020-01-01", job.StartDate);
        Assert.Equal("2024-12-01", job.EndDate);
        Assert.False(job.IsCurrent);

        var lang = Assert.Single(r.Languages);
        Assert.Equal("English", lang.LanguageCode);
        Assert.Equal("VeryGood", lang.Level);
    }

    [Fact]
    public void EnglishCv_TwoExperiencesLanguagesEducation()
    {
        var r = CvTextParser.Parse(EnglishCv, Lookups);
        Assert.Equal("John Michael Carter", r.FullName);
        Assert.Equal("الإسكندرية", r.Governorate);
        Assert.Equal("محاسب", r.JobTitle);
        Assert.Equal("Higher", r.EducationLevel);
        Assert.Equal("Commerce", r.FacultyName);
        Assert.Equal("Accounting", r.Specialization);
        Assert.Equal("Alexandria University", r.University);
        Assert.Equal(2016, r.GraduationYear);
        Assert.Contains("Excel", r.ComputerSkillsDetail);

        Assert.Equal(2, r.Experiences.Count);
        Assert.Equal("Senior Accountant", r.Experiences[0].JobTitle);
        Assert.Equal("Delta Trading Co", r.Experiences[0].CompanyName);
        Assert.Equal("2020-01-01", r.Experiences[0].StartDate);
        Assert.True(r.Experiences[0].IsCurrent);
        Assert.Equal("Prepared monthly financial statements and reconciled bank accounts.", r.Experiences[0].Responsibilities);
        Assert.Equal("Accountant", r.Experiences[1].JobTitle);
        Assert.Equal("Nile Logistics", r.Experiences[1].CompanyName);
        Assert.Equal("2016-06-01", r.Experiences[1].StartDate);
        Assert.Equal("2019-12-01", r.Experiences[1].EndDate);

        Assert.Collection(r.Languages,
            l => { Assert.Equal("Arabic", l.LanguageCode); Assert.Equal("Excellent", l.Level); },
            l => { Assert.Equal("English", l.LanguageCode); Assert.Equal("Excellent", l.Level); });
    }

    private const string LabelledCv = "السيرة الذاتية\nالاسم: كيرلس عادل منير\nالنوع: ذكر\nالحالة الاجتماعية: متزوج ويعول\nالموقف من التجنيد: أدى الخدمة بتقدير جيد جدا\nالعنوان: 4 شارع التحرير، الدقي، الجيزة\nالمسمى الوظيفي: مهندس مدني\n\nنبذة مختصرة\nمهندس مدني عندي خبرة في الإشراف على المواقع.\n\nالخبرات العملية\nمهندس موقع - شركة المقاولون العرب\n2015 - 2019\n• الإشراف على التنفيذ\n• متابعة المقاولين\n\nالدورات التدريبية\nإدارة المشروعات PMP - الجامعة الأمريكية - 2018\nشهادة ICDL - وزارة الاتصالات - 2014\n\nاللغات\nالعربية: اللغة الأم\nالإنجليزية: متوسط\nالفرنسية";

    [Fact]
    public void LabelledCv_PersonalFieldsCoursesAndSummary()
    {
        var r = CvTextParser.Parse(LabelledCv, Lookups);
        Assert.Equal("كيرلس عادل منير", r.FullName);
        Assert.Equal("Male", r.Gender);
        Assert.Equal("MarriedWithDependents", r.SocialStatus);
        Assert.Equal("Completed", r.ConscriptionStatus);
        Assert.Equal("VeryGood", r.ConscriptionServiceRating);
        Assert.Equal("الجيزة", r.Governorate);
        Assert.Equal("الدقي", r.City);
        Assert.Equal("مهندس مدني", r.JobTitle);
        Assert.Equal(Engineering, r.JobTitleCategoryId);
        Assert.Equal("مهندس مدني عندي خبرة في الإشراف على المواقع.", r.CareerSummary);

        var job = Assert.Single(r.Experiences);
        Assert.Equal("مهندس موقع", job.JobTitle);
        Assert.Equal("شركة المقاولون العرب", job.CompanyName);
        Assert.Equal("2015-01-01", job.StartDate);
        Assert.Equal("2019-12-01", job.EndDate);
        Assert.Equal("الإشراف على التنفيذ\nمتابعة المقاولين", job.Responsibilities);
        Assert.Equal((byte)5, r.YearsOfExperience);

        Assert.Equal(2, r.Courses.Count);
        Assert.Equal("إدارة المشروعات PMP", r.Courses[0].Title);
        Assert.Equal("الجامعة الأمريكية", r.Courses[0].Institution);
        Assert.Equal(2018, r.Courses[0].AchievedYear);
        Assert.Equal("Training", r.Courses[0].Kind);
        Assert.Equal("Certificate", r.Courses[1].Kind);
        Assert.Contains("ICDL", r.ComputerSkillsDetail);

        Assert.Collection(r.Languages,
            l => { Assert.Equal("Arabic", l.LanguageCode); Assert.Equal("Excellent", l.Level); },
            l => { Assert.Equal("English", l.LanguageCode); Assert.Equal("Fair", l.Level); },
            l => { Assert.Equal("French", l.LanguageCode); Assert.Equal("Good", l.Level); });
    }

    [Theory]
    [InlineData("الموقف من التجنيد: معافى نهائي (عائل)", "Exempted", "نهائي عائل")]
    [InlineData("Military status: Postponed", "Deferred", null)]
    [InlineData("الجنسية: مصري", null, null)]
    public void Conscription(string text, string? status, string? reason)
    {
        var r = CvTextParser.Parse(text, Lookups);
        Assert.Equal(status, r.ConscriptionStatus);
        Assert.Equal(reason, r.ConscriptionExemptionReason);
        Assert.Null(r.Gender is "Female" ? "x" : null);
    }

    [Fact]
    public void UniversityNameIsNotTheGovernorate()
    {
        var r = CvTextParser.Parse("مينا جرجس\n\nالتعليم\nبكالوريوس هندسة، جامعة القاهرة، 2018", Lookups);
        Assert.Null(r.Governorate);
        Assert.Equal("جامعة القاهرة", r.University);
        Assert.Equal("هندسة", r.FacultyName);
    }

    /// <summary>What OCR.space returned for the made-up PDF CV used in the 2026-12-17 screen test.</summary>
    private const string OcrPdfCv = "# كيرلس عادل منير\nمحاسب\n\n## البيانات الشخصية\nتاريخ الميلاد: 12/05/1995\nالنوع: ذكر\nالحالة الاجتماعية: متزوج\nالموقف من التجنيد: أدى الخدمة بتقدير جيد جدا\nالعنوان: 4 شارع التحرير، الدقي، الجيزة\nالموبايل: 01229876543\nالبريد الإلكتروني: kirollos.test@example.com\n\n## نبذة مختصرة\nمحاسب عندي خبرة في إعداد القوائم المالية والضرائب.\n\n## المؤهل الدراسي\nبكالوريوس التجارة، شعبة المحاسبة، جامعة القاهرة، دفعة 2017\n\n## الخبرات العملية\nمحاسب في شركة النور للتجارة من يناير 2020 حتى الآن\n* إعداد القيود اليومية والتسويات البنكية\nمحاسب مساعد - مكتب الأمل للمحاسبة\n2017 - 2019\n* مراجعة الفواتير";

    [Fact]
    public void OcrPdfCv_HeadingsCityAndShortTitle()
    {
        var lookups = new CvLookups(
            [new CvPlace("الجيزة", ["الدقي", "الهرم", "الجيزة"])],
            [new CvJobTitle(Accounting, "محاسب تكاليف"), new CvJobTitle(Accounting, "محاسب عام"), new CvJobTitle(Accounting, "محاسب حديث التخرج")]);
        var r = CvTextParser.Parse(OcrPdfCv, lookups);
        Assert.Equal("محاسب عندي خبرة في إعداد القوائم المالية والضرائب.", r.CareerSummary);
        Assert.Equal("الدقي", r.City);
        Assert.Equal("محاسب عام", r.JobTitle);
        Assert.Equal(2, r.Experiences.Count);
    }
}

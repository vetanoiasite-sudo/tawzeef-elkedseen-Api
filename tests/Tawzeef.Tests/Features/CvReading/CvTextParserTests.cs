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
}

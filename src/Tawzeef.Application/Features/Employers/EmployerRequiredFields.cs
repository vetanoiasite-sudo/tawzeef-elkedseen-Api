using Tawzeef.Domain.Entities.Employers;

namespace Tawzeef.Application.Features.Employers;

/// <summary>Confirmed 2026-12-16 (product owner): the company's governorate, city, address and
/// activity are required — asked at sign-up, and a company missing any of them (registered before
/// this) can't be sent for review or approved by the office until it's filled in.</summary>
public static class EmployerRequiredFields
{
    public static List<string> Missing(Employer e)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(e.Governorate)) missing.Add("المحافظة");
        if (string.IsNullOrWhiteSpace(e.City)) missing.Add("المدينة");
        if (string.IsNullOrWhiteSpace(e.Address)) missing.Add("العنوان");
        if (string.IsNullOrWhiteSpace(e.BusinessActivity)) missing.Add("نشاط الشركة");
        return missing;
    }

    public static string MissingMessage(IEnumerable<string> missing) =>
        $"كمّل بيانات الشركة الأول — الناقص: {string.Join("، ", missing)}.";
}

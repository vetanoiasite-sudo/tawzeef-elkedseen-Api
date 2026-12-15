using Tawzeef.Application.Common;

namespace Tawzeef.Application.Features.Employers;

/// <summary>Confirmed 2026-12-03 (product owner): the website/page link is optional; the
/// recruitment officer's name + phone are required from the employer, email optional. Shared by
/// registration, the employer's own profile edit and the office's correction form.</summary>
internal static partial class EmployerContactRules
{
    /// <summary>Accepts "example.com" or "facebook.com/page" as well as a full URL — stores it with
    /// https:// so it's always a working link. Empty → null.</summary>
    public static (string? Value, string? Error) NormalizeWebsite(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        var value = raw.Trim();
        if (!value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            value = "https://" + value;

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.Host.Contains('.')
            && value.Length <= 300
                ? (value, null)
                : (null, "لينك الموقع أو الصفحة مش صحيح.");
    }

    /// <summary>2026-12-15: the recruitment officer's number is a person's mobile — Egyptian only,
    /// stored as "01XXXXXXXXX" (EgyptianMobile). Empty → null.</summary>
    public static string? NormalizePhone(string? phone) => EgyptianMobile.Normalize(phone);

    /// <summary>Name + phone required (employer-side only — the office may not know them).</summary>
    public static string? ValidateHiringContact(string? name, string? phone)
    {
        if (string.IsNullOrWhiteSpace(name)) return "اسم مسئول التوظيف مطلوب.";
        if (string.IsNullOrWhiteSpace(phone)) return "رقم مسئول التوظيف مطلوب.";
        return null;
    }

    public static string? ValidatePhoneIfPresent(string? phone)
        => string.IsNullOrWhiteSpace(phone) || EgyptianMobile.Normalize(phone) is not null
            ? null
            : "رقم مسئول التوظيف لازم يكون رقم موبايل مصري صحيح (11 رقم يبدأ بـ 010 أو 011 أو 012 أو 015).";
}

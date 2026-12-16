using System.Text;

namespace Tawzeef.Application.Common;

/// <summary>Confirmed 2026-12-15 (UX review, product owner): a person's own mobile number — job
/// seeker, company representative, advertiser, data-entry worker, recruitment officer — must be an
/// Egyptian mobile (01 then 0/1/2/5 then 8 digits) and is always stored the same way, "01XXXXXXXXX".
/// Before this any 8–15 digits were accepted, so a 13-digit number the office could never call got
/// saved, and "010…" and "+2010…" counted as two different people (two accounts, one phone).
/// The user may type "010…", "+2010…", "2010…" or "002010…", with spaces/dashes, in Arabic-Indic
/// digits too — all become "010…". Company landlines (CompanyPhone, office Phone) are not this.</summary>
public static class EgyptianMobile
{
    public const string InvalidMessage = "رقم الموبايل لازم يكون رقم موبايل مصري صحيح (11 رقم يبدأ بـ 010 أو 011 أو 012 أو 015).";

    /// <summary>The stored form "01XXXXXXXXX", or null when the input is not an Egyptian mobile.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is >= '0' and <= '9') sb.Append(ch);
            else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠'))); // ٠-٩
            else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰'))); // ۰-۹
            else if (ch is ' ' or '-' or '(' or ')' or ' ') continue;
            else if (ch == '+' && sb.Length == 0) continue;
            else return null;
        }

        var digits = sb.ToString();
        if (digits.StartsWith("0020")) digits = "0" + digits[4..];
        else if (digits.StartsWith("20") && digits.Length == 12) digits = "0" + digits[2..];

        return IsCanonical(digits) ? digits : null;
    }

    public const string InvalidContactMessage = "رقم التواصل لازم يكون رقم موبايل أو أرضي مصري صحيح، زي 01012345678 أو 0235551234.";

    /// <summary>2026-12-16: the office's payment-contact number (shown to companies and advertisers
    /// so they can pay) took anything — "012" got saved. It may be an Egyptian mobile (stored
    /// "01XXXXXXXXX") or a landline: 0, an area code that isn't 1, then 7–8 digits (stored as
    /// digits). Null when it's neither.</summary>
    public static string? NormalizeMobileOrLandline(string? raw)
    {
        var mobile = Normalize(raw);
        if (mobile is not null) return mobile;
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is >= '0' and <= '9') sb.Append(ch);
            else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch is ' ' or '-' or '(' or ')' or '\u00A0') continue;
            else return null;
        }
        var digits = sb.ToString();
        return digits.Length is 9 or 10 && digits[0] == '0' && digits[1] is >= '2' and <= '9' ? digits : null;
    }

    public static bool IsCanonical(string? value) =>
        value is { Length: 11 }
        && value[0] == '0' && value[1] == '1' && value[2] is '0' or '1' or '2' or '5'
        && value.All(char.IsAsciiDigit);
}

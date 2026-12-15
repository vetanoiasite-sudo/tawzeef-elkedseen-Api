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

    public static bool IsCanonical(string? value) =>
        value is { Length: 11 }
        && value[0] == '0' && value[1] == '1' && value[2] is '0' or '1' or '2' or '5'
        && value.All(char.IsAsciiDigit);
}

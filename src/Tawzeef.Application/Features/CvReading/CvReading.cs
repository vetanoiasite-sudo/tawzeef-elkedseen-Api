using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Auth;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.CvReading;

/// <summary>Reading a CV (confirmed 2026-12-16): the job seeker in the sign-up wizard, or the
/// data-entry clerk for a worker, uploads a CV (photo or PDF); OCR.space turns it into text and
/// <see cref="CvTextParser"/> picks out only the fields it can recognise with certainty (mobile,
/// email, birth date, address, skills). Everything else stays for the person to copy from the
/// text. The national ID is never filled from OCR (product owner: it is the login identity and
/// OCR was seen dropping digits). Nothing is stored — the file is only read and forgotten.</summary>
public class CvReadDto
{
    public string Text { get; set; } = string.Empty;
    public string? MobileNumber { get; set; }
    public string? Email { get; set; }
    /// <summary>"yyyy-MM-dd".</summary>
    public string? DateOfBirth { get; set; }
    public string? Address { get; set; }
    public string? Skills { get; set; }
}

/// <summary>Turns a CV file into plain text (OCR.space in production).</summary>
public interface ICvTextReader
{
    /// <summary>The text, or an Arabic message saying why it couldn't be read.</summary>
    Task<(string? Text, string? Error)> ReadTextAsync(Stream file, string fileName, string contentType, CancellationToken ct);
}

public interface ICvReadingService
{
    /// <summary>Sign-up wizard: the account doesn't exist yet, so the caller proves a verified
    /// (still unused) registration email code instead — nobody can use the OCR quota anonymously.</summary>
    Task<ServiceResult<CvReadDto>> ReadForRegistrationAsync(string email, string otpToken, Stream file, string fileName, string contentType, long length, CancellationToken ct);

    Task<ServiceResult<CvReadDto>> ReadAsync(Stream file, string fileName, string contentType, long length, CancellationToken ct);
}

public class CvReadingService(IUnitOfWork uow, ICvTextReader reader) : ICvReadingService
{
    /// <summary>OCR.space's free plan refuses files over 1 MB; photos are shrunk in the browser
    /// before they are sent.</summary>
    public const long MaxBytes = 1024 * 1024;

    private static readonly string[] AllowedTypes = ["application/pdf", "image/jpeg", "image/png", "image/webp"];

    public async Task<ServiceResult<CvReadDto>> ReadForRegistrationAsync(string email, string otpToken, Stream file, string fileName, string contentType, long length, CancellationToken ct)
    {
        var mail = (email ?? string.Empty).Trim();
        var token = (otpToken ?? string.Empty).Trim();
        var verified = mail.Length > 0 && token.Length > 0 && await uow.Repository<OtpVerification>().FindAsync(
            o => o.Email == mail
                && o.Purpose == OtpPurpose.Registration
                && o.VerifiedToken == token
                && o.VerifiedTokenUsedAt == null
                && o.VerifiedTokenExpiresAt > DateTime.UtcNow,
            ct: ct) is not null;
        if (!verified) return ServiceResult<CvReadDto>.Invalid("لازم تأكّد البريد الإلكتروني الأول.");
        return await ReadAsync(file, fileName, contentType, length, ct);
    }

    public async Task<ServiceResult<CvReadDto>> ReadAsync(Stream file, string fileName, string contentType, long length, CancellationToken ct)
    {
        if (length <= 0) return ServiceResult<CvReadDto>.Invalid("الملف مطلوب.");
        if (!AllowedTypes.Contains((contentType ?? string.Empty).ToLowerInvariant()))
            return ServiceResult<CvReadDto>.Invalid("ارفع الـ CV صورة (JPG أو PNG) أو ملف PDF.");
        if (length > MaxBytes)
            return ServiceResult<CvReadDto>.Invalid("الملف أكبر من 1 ميجا — لو PDF، صوّر الـ CV بالموبايل وارفع الصورة بداله.");

        var (text, error) = await reader.ReadTextAsync(file, fileName, contentType!, ct);
        if (error is not null) return ServiceResult<CvReadDto>.Invalid(error);
        if (string.IsNullOrWhiteSpace(text))
            return ServiceResult<CvReadDto>.Invalid("مقدرناش نقرا أي كلام من الملف ده — جرّب صورة أوضح.");
        return ServiceResult<CvReadDto>.Success(CvTextParser.Parse(text));
    }
}

/// <summary>Picks the sure fields out of OCR text. Deliberately conservative: a field is filled
/// only when it is clearly labelled (or, for mobile/email, unmistakable by its shape).</summary>
public static class CvTextParser
{
    private static readonly Regex EmailRx = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
    private static readonly Regex MobileRx = new(@"(?<![\d])(?:\+?20|0020)?[\s\-]*0?1[\s\-]*[0125](?:[\s\-]*\d){8}(?![\d])", RegexOptions.Compiled);
    private static readonly Regex BirthLabelRx = new(@"(تاريخ\s*(ال)?ميلاد|الميلاد|مواليد|date\s*of\s*birth|birth\s*date|\bdob\b|\bborn\b)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AddressLabelRx = new(@"^(العنوان|عنوان\s*السكن|محل\s*الإقامة|محل\s*الاقامة|السكن|address)\s*[:：\-]\s*(?<v>.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SkillsHeadingRx = new(@"^(المهارات(\s*(الشخصية|الفنية|المهنية|واللغات))?|المهارات\s*و\s*اللغات|مهارات|skills|key\s*skills|technical\s*skills)\s*[:：\-]?\s*(?<inline>.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OtherHeadingRx = new(@"^(البيانات\s*الشخصية|بيانات\s*التواصل|بيانات\s*الاتصال|المؤهل(ات)?(\s*الدراسي(ة)?)?|التعليم|الخبرات?(\s*العملية)?|الخبرة(\s*العملية)?|الدورات(\s*التدريبية)?|الكورسات|الشهادات|اللغات|نبذة(\s*مختصرة)?|الهدف(\s*الوظيفي)?|المراجع|الهوايات|contact|personal\s*(info|information|details)|education|experience|work\s*experience|courses|certifications?|languages|summary|profile|objective|references|hobbies)\s*[:：]?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Dictionary<string, int> Months = new(StringComparer.OrdinalIgnoreCase)
    {
        ["يناير"] = 1, ["فبراير"] = 2, ["مارس"] = 3, ["أبريل"] = 4, ["ابريل"] = 4, ["إبريل"] = 4, ["مايو"] = 5,
        ["يونيو"] = 6, ["يونية"] = 6, ["يوليو"] = 7, ["يولية"] = 7, ["أغسطس"] = 8, ["اغسطس"] = 8, ["سبتمبر"] = 9,
        ["أكتوبر"] = 10, ["اكتوبر"] = 10, ["نوفمبر"] = 11, ["ديسمبر"] = 12,
        ["jan"] = 1, ["january"] = 1, ["feb"] = 2, ["february"] = 2, ["mar"] = 3, ["march"] = 3, ["apr"] = 4, ["april"] = 4,
        ["may"] = 5, ["jun"] = 6, ["june"] = 6, ["jul"] = 7, ["july"] = 7, ["aug"] = 8, ["august"] = 8, ["sep"] = 9, ["sept"] = 9,
        ["september"] = 9, ["oct"] = 10, ["october"] = 10, ["nov"] = 11, ["november"] = 11, ["dec"] = 12, ["december"] = 12,
    };

    public static CvReadDto Parse(string rawText)
    {
        var text = NormalizeDigits(rawText ?? string.Empty).Replace("\r", string.Empty);
        var lines = text.Split('\n').Select(CleanLine).ToList();

        return new CvReadDto
        {
            Text = (rawText ?? string.Empty).Replace("\r", string.Empty).Trim(),
            Email = EmailRx.Match(text) is { Success: true } e ? e.Value.ToLowerInvariant() : null,
            MobileNumber = FindMobile(text),
            DateOfBirth = FindBirthDate(lines),
            Address = FindAddress(lines),
            Skills = FindSkills(lines),
        };
    }

    private static string? FindMobile(string text)
    {
        foreach (Match m in MobileRx.Matches(text))
        {
            var normalized = EgyptianMobile.Normalize(m.Value.Trim());
            if (normalized is not null) return normalized;
        }
        return null;
    }

    private static string? FindBirthDate(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var label = BirthLabelRx.Match(lines[i]);
            if (!label.Success) continue;
            // The date is on the same line after the label, or alone on the next line.
            var date = ParseDate(lines[i][(label.Index + label.Length)..]) ?? (i + 1 < lines.Count ? ParseDate(lines[i + 1]) : null);
            if (date is not null) return date;
        }
        return null;
    }

    private static string? ParseDate(string s)
    {
        s = s.Trim().TrimStart(':', '：', '-', ' ');
        int d, m, y;
        Match x;
        if ((x = Regex.Match(s, @"\b(\d{4})[\/\-.](\d{1,2})[\/\-.](\d{1,2})\b")).Success)
            (y, m, d) = (int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value), int.Parse(x.Groups[3].Value));
        else if ((x = Regex.Match(s, @"\b(\d{1,2})[\/\-.](\d{1,2})[\/\-.](\d{4})\b")).Success)
            (d, m, y) = (int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value), int.Parse(x.Groups[3].Value));
        else if ((x = Regex.Match(s, @"\b(\d{1,2})\s*(?:من\s*)?([\p{L}]+)\.?,?\s*(\d{4})\b")).Success && Months.TryGetValue(x.Groups[2].Value, out m))
            (d, y) = (int.Parse(x.Groups[1].Value), int.Parse(x.Groups[3].Value));
        else if ((x = Regex.Match(s, @"\b([\p{L}]+)\.?\s+(\d{1,2}),?\s*(\d{4})\b")).Success && Months.TryGetValue(x.Groups[1].Value, out m))
            (d, y) = (int.Parse(x.Groups[2].Value), int.Parse(x.Groups[3].Value));
        else return null;

        // Only a believable birth date: 14–80 years old, and a real calendar day.
        var now = DateTime.UtcNow.Year;
        if (y < now - 80 || y > now - 14 || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return null;
        return new DateTime(y, m, d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string? FindAddress(List<string> lines)
    {
        foreach (var line in lines)
        {
            var m = AddressLabelRx.Match(line);
            if (!m.Success) continue;
            var v = m.Groups["v"].Value.Trim().TrimEnd('.', '،', ',');
            if (v.Length >= 3) return v.Length > 300 ? v[..300] : v;
        }
        return null;
    }

    private static string? FindSkills(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var h = SkillsHeadingRx.Match(lines[i]);
            if (!h.Success) continue;

            var items = new List<string>();
            var inline = h.Groups["inline"].Value.Trim();
            if (inline.Length > 0) items.Add(inline);
            else
            {
                for (var j = i + 1; j < lines.Count && items.Count < 10; j++)
                {
                    var l = lines[j];
                    if (l.Length == 0) { if (items.Count > 0) break; continue; }
                    if (OtherHeadingRx.IsMatch(l) || SkillsHeadingRx.IsMatch(l)) break;
                    // "اللغة الإنجليزية: جيد جدا" under "المهارات واللغات" is a language, not a skill.
                    if (Regex.IsMatch(l, @"^(اللغة|لغة|english|arabic|french|german)\b.*[:：]", RegexOptions.IgnoreCase)) continue;
                    items.Add(l);
                }
            }
            var skills = string.Join("، ", items.Select(s => s.Trim().TrimEnd('.', '،', ',')).Where(s => s.Length > 0));
            if (skills.Length > 0) return skills.Length > 500 ? skills[..500] : skills;
        }
        return null;
    }

    private static string CleanLine(string line) =>
        Regex.Replace(line, @"^\s*(#+|[•●▪◦\*\-–·]+)\s*", string.Empty).Replace("**", string.Empty).Trim();

    private static string NormalizeDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(ch switch
            {
                >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                _ => ch,
            });
        return sb.ToString();
    }
}

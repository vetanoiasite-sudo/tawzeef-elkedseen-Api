using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tawzeef.Application.Common;

namespace Tawzeef.Application.Features.CvReading;

/// <summary>The lists a CV is matched against: governorates with their cities, and the fixed job
/// titles (names exactly as the forms' selects use them).</summary>
public sealed record CvLookups(IReadOnlyList<CvPlace> Governorates, IReadOnlyList<CvJobTitle> JobTitles)
{
    public static readonly CvLookups Empty = new([], []);
}

public sealed record CvPlace(string Name, IReadOnlyList<string> Cities);

public sealed record CvJobTitle(Guid CategoryId, string Name);

/// <summary>Turns a CV's OCR text into form fields with fixed rules (confirmed 2026-12-17, product
/// owner: "everything it can find", no AI). Rules only understand CVs with recognisable headings
/// and labels ("الاسم:", "الخبرات العملية", "Education" …), so whatever is filled is shown for the
/// person to review and edit — nothing here is ever saved on its own. Never the national ID.</summary>
public static class CvTextParser
{
    private const RegexOptions Opt = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex EmailRx = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
    private static readonly Regex MobileRx = new(@"(?<![\d])(?:\+?20|0020)?[\s\-]*0?1[\s\-]*[0125](?:[\s\-]*\d){8}(?![\d])", RegexOptions.Compiled);
    private static readonly Regex BirthLabelRx = new(@"(تاريخ\s*(ال)?ميلاد|الميلاد|مواليد|date\s*of\s*birth|birth\s*date|\bdob\b|\bborn\b)", Opt);
    private static readonly Regex AddressLabelRx = new(@"^(العنوان|عنوان\s*السكن|محل\s*الإقامة|محل\s*الاقامة|السكن|address)\s*[:：\-]\s*(?<v>.+)$", Opt);
    private static readonly Regex SkillsHeadingRx = new(@"^(المهارات(\s*(الشخصية|الفنية|المهنية|واللغات))?|المهارات\s*و\s*اللغات|مهارات|skills|key\s*skills|technical\s*skills)\s*[:：\-]?\s*(?<inline>.*)$", Opt);

    private enum Section { None, Personal, Contact, Summary, Education, Experience, Courses, Languages, Skills, Other }

    private static readonly (Section Kind, Regex Rx)[] Headings =
    [
        (Section.Personal, new(@"^(البيانات|المعلومات)\s*الشخصية|^personal\s*(info|information|details|data)", Opt)),
        (Section.Contact, new(@"^(بيانات|معلومات)\s*(التواصل|الاتصال)|^contact(\s*(info|information|details))?", Opt)),
        (Section.Summary, new(@"^(نبذة(\s*(مختصرة|عني|شخصية))?|الملخص(\s*المهني)?|ملخص|الهدف(\s*الوظيفي)?|profile|summary|professional\s*summary|about(\s*me)?|(career\s*)?objective)", Opt)),
        (Section.Education, new(@"^(المؤهل(ات)?(\s*(الدراسية?|العلمية?|الدراسي|العلمي))?|التعليم|الدراسة|education|academic\s*(background|qualifications)|qualifications)", Opt)),
        (Section.Experience, new(@"^(الخبرات?(\s*(العملية|السابقة|المهنية))?|الخبرة(\s*(العملية|المهنية))?|تاريخ\s*العمل|(work\s*|professional\s*)?experience|employment(\s*history)?|work\s*history)", Opt)),
        (Section.Courses, new(@"^(الدورات(\s*(التدريبية|والشهادات))?|الكورسات|الشهادات(\s*والدورات)?|التدريب|courses|trainings?|training\s*courses|certifications?|certificates)", Opt)),
        (Section.Languages, new(@"^(اللغات|languages)", Opt)),
        (Section.Skills, new(@"^(المهارات(\s*(الشخصية|الفنية|المهنية|واللغات))?|المهارات\s*و\s*اللغات|مهارات(\s*الكمبيوتر)?|(key\s*|technical\s*|soft\s*|computer\s*)?skills)", Opt)),
        (Section.Other, new(@"^(المراجع|الهوايات|الأنشطة|الانشطة|المشاريع|references|hobbies|interests|activities|projects)", Opt)),
    ];

    private static readonly Dictionary<string, int> Months = new(StringComparer.OrdinalIgnoreCase)
    {
        ["يناير"] = 1, ["فبراير"] = 2, ["مارس"] = 3, ["أبريل"] = 4, ["ابريل"] = 4, ["إبريل"] = 4, ["مايو"] = 5,
        ["يونيو"] = 6, ["يونية"] = 6, ["يوليو"] = 7, ["يولية"] = 7, ["أغسطس"] = 8, ["اغسطس"] = 8, ["سبتمبر"] = 9,
        ["أكتوبر"] = 10, ["اكتوبر"] = 10, ["نوفمبر"] = 11, ["ديسمبر"] = 12,
        ["jan"] = 1, ["january"] = 1, ["feb"] = 2, ["february"] = 2, ["mar"] = 3, ["march"] = 3, ["apr"] = 4, ["april"] = 4,
        ["may"] = 5, ["jun"] = 6, ["june"] = 6, ["jul"] = 7, ["july"] = 7, ["aug"] = 8, ["august"] = 8, ["sep"] = 9, ["sept"] = 9,
        ["september"] = 9, ["oct"] = 10, ["october"] = 10, ["nov"] = 11, ["november"] = 11, ["dec"] = 12, ["december"] = 12,
    };

    private sealed record Line(string Text, bool Bullet);

    public static CvReadDto Parse(string rawText, CvLookups? lookups = null)
    {
        lookups ??= CvLookups.Empty;
        var text = NormalizeDigits(rawText ?? string.Empty).Replace("\r", string.Empty);
        var lines = text.Split('\n').Select(ToLine).ToList();
        var plain = lines.Select(l => l.Text).ToList();
        var sections = SplitSections(lines);

        var dto = new CvReadDto
        {
            Text = (rawText ?? string.Empty).Replace("\r", string.Empty).Trim(),
            Email = EmailRx.Match(text) is { Success: true } e ? e.Value.ToLowerInvariant() : null,
            MobileNumber = FindMobile(text),
            DateOfBirth = FindBirthDate(plain),
            Address = FindAddress(plain),
            Skills = FindSkills(plain),
            FullName = FindFullName(lines),
            Gender = FindGender(plain),
            SocialStatus = FindSocialStatus(plain),
            CareerSummary = Cap(Join(Get(sections, Section.Summary), " "), 2000),
        };

        FindConscription(plain, dto);
        if (dto.Gender is null && dto.ConscriptionStatus is not null) dto.Gender = "Male";

        FindPlace(lines, dto.Address, lookups, dto);
        FindEducation(Get(sections, Section.Education) is { Count: > 0 } edu ? edu : lines, dto);
        FindComputerSkills(sections, lines, dto);
        dto.Languages = FindLanguages(sections, lines);
        dto.Courses = FindCourses(Get(sections, Section.Courses));
        dto.Experiences = FindExperiences(Get(sections, Section.Experience));

        var months = dto.Experiences.Sum(ExperienceMonths);
        if (months > 0) dto.YearsOfExperience = (byte)Math.Min(50, months / 12);

        if (IsStudent(sections, lines)) dto.CareerLevel = "Student";
        else if (dto.Experiences.Count > 0) dto.CareerLevel = "Experienced";

        FindJobTitle(lines, sections, dto, lookups);
        return dto;
    }

    // ───────────────────────── lines & sections ─────────────────────────

    private static Line ToLine(string raw)
    {
        var bullet = Regex.IsMatch(raw, @"^\s*([•●▪◦\*\-–·►✓✔]+)\s*");
        var t = Regex.Replace(raw, @"^\s*(#+|[•●▪◦\*\-–·►✓✔]+)\s*", string.Empty).Replace("**", string.Empty).Trim();
        return new Line(t, bullet);
    }

    private static Section? HeadingOf(string line, out string inline)
    {
        inline = string.Empty;
        if (line.Length == 0 || line.Length > 70) return null;
        foreach (var (kind, rx) in Headings)
        {
            var m = rx.Match(line);
            if (!m.Success) continue;
            var rest = line[(m.Index + m.Length)..];
            // A heading is the whole line, or "Heading: content" — never a sentence that merely starts with the word.
            var trimmed = rest.TrimStart();
            if (trimmed.Length == 0) return kind;
            if (trimmed[0] is ':' or '：' or '-' or '–')
            {
                inline = trimmed[1..].Trim();
                return kind;
            }
        }
        return null;
    }

    private static Dictionary<Section, List<Line>> SplitSections(List<Line> lines)
    {
        var result = new Dictionary<Section, List<Line>>();
        var current = Section.None;
        foreach (var line in lines)
        {
            var kind = HeadingOf(line.Text, out var inline);
            if (kind is not null)
            {
                current = kind.Value;
                if (inline.Length > 0) Add(current, new Line(inline, false));
                continue;
            }
            if (current != Section.None) Add(current, line);
        }
        return result;

        void Add(Section s, Line l)
        {
            if (!result.TryGetValue(s, out var list)) result[s] = list = [];
            list.Add(l);
        }
    }

    private static List<Line> Get(Dictionary<Section, List<Line>> sections, Section s) =>
        sections.TryGetValue(s, out var l) ? l : [];

    private static string? Join(List<Line> lines, string sep)
    {
        var s = string.Join(sep, lines.Select(l => l.Text).Where(t => t.Length > 0)).Trim();
        return s.Length == 0 ? null : s;
    }

    private static string? LabelValue(List<string> lines, Regex label)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var m = label.Match(lines[i]);
            if (!m.Success || m.Index != 0) continue;
            var rest = lines[i][m.Length..].Trim();
            if (rest.Length > 0 && rest[0] is ':' or '：' or '-' or '–') rest = rest[1..].Trim();
            else if (rest.Length > 0) continue; // "Name" inside a sentence, not a label
            if (rest.Length == 0 && i + 1 < lines.Count) rest = lines[i + 1].Trim();
            if (rest.Length > 0) return rest;
        }
        return null;
    }

    // ───────────────────────── personal ─────────────────────────

    private static readonly Regex NameLabelRx = new(@"^(الاسم(\s*(بالكامل|الكامل|رباعي|ثلاثي))?|اسم\s*المتقدم|full\s*name|name)\s*(?=[:：\-–])", Opt);
    private static readonly Regex NotNameRx = new(@"(سيرة|السيرة|ذاتية|curriculum|vitae|\bcv\b|c\.v|resume|résumé)", Opt);

    private static string? FindFullName(List<Line> lines)
    {
        var labelled = LabelValue(lines.Select(l => l.Text).ToList(), NameLabelRx);
        if (labelled is not null && IsNameLike(labelled)) return Cap(labelled, 200);

        // Most CVs start with the name: the first short line of letters only.
        foreach (var l in lines.Where(l => l.Text.Length > 0).Take(4))
        {
            if (HeadingOf(l.Text, out _) is not null || NotNameRx.IsMatch(l.Text)) continue;
            if (IsNameLike(l.Text)) return Cap(l.Text, 200);
            break;
        }
        return null;
    }

    private static bool IsNameLike(string s)
    {
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is >= 2 and <= 6 && s.Length <= 60 && words.All(w => w.All(c => char.IsLetter(c) || c is '.' or '\''))
            && !NotNameRx.IsMatch(s);
    }

    private static readonly Regex GenderLabelRx = new(@"^(النوع|الجنس|gender|sex)", Opt);

    private static string? FindGender(List<string> lines)
    {
        var v = LabelValue(lines, GenderLabelRx);
        if (v is null) return null;
        if (Regex.IsMatch(v, @"أنثى|انثى|انثي|أنثي|female", RegexOptions.IgnoreCase)) return "Female";
        if (Regex.IsMatch(v, @"ذكر|male", RegexOptions.IgnoreCase)) return "Male";
        return null;
    }

    private static readonly Regex SocialLabelRx = new(@"^(الحالة\s*الاجتماعية|الحاله\s*الاجتماعيه|marital\s*status|social\s*status)", Opt);

    private static string? FindSocialStatus(List<string> lines)
    {
        var v = LabelValue(lines, SocialLabelRx);
        if (v is null) return null;
        if (Regex.IsMatch(v, @"يعول|with\s*(children|kids|dependents)", RegexOptions.IgnoreCase)) return "MarriedWithDependents";
        if (Regex.IsMatch(v, @"أعزب|اعزب|عزباء|آنسة|انسة|unmarried|single", RegexOptions.IgnoreCase)) return "Single";
        if (Regex.IsMatch(v, @"متزوج|married", RegexOptions.IgnoreCase)) return "Married";
        return null;
    }

    private static readonly Regex ConscriptionLabelRx = new(@"^(الموقف\s*من\s*(التجنيد|الخدمة\s*العسكرية)|موقف\s*التجنيد|التجنيد|الخدمة\s*العسكرية|military\s*(status|service))", Opt);

    private static void FindConscription(List<string> lines, CvReadDto dto)
    {
        var v = LabelValue(lines, ConscriptionLabelRx);
        if (v is null) return;
        var ex = Regex.Match(v, @"إعفاء|اعفاء|معافى|معافي|معاف|معفى|معفي|exempt(ed|ion)?", RegexOptions.IgnoreCase);
        if (ex.Success)
        {
            dto.ConscriptionStatus = "Exempted";
            var reason = Regex.Replace(v[..ex.Index] + " " + v[(ex.Index + ex.Length)..], @"[()\[\]]", " ");
            reason = Regex.Replace(reason, @"\s+", " ").Trim(' ', '-', '–', ':', '،', ',', '.');
            if (reason.Length >= 2) dto.ConscriptionExemptionReason = Cap(reason, 300);
            return;
        }
        if (Regex.IsMatch(v, @"مؤجل|موجل|تأجيل|تاجيل|postpon|defer", RegexOptions.IgnoreCase))
        {
            dto.ConscriptionStatus = "Deferred";
            return;
        }
        if (Regex.IsMatch(v, @"أدى|ادى|أدي|ادي|أنهى|انهى|أنهي|تمت|تم\s*أداء|منتهي|complet|finish|done|fulfil", RegexOptions.IgnoreCase))
        {
            dto.ConscriptionStatus = "Completed";
            dto.ConscriptionServiceRating =
                Regex.IsMatch(v, @"ممتاز|excellent", RegexOptions.IgnoreCase) ? "Excellent"
                : Regex.IsMatch(v, @"جيد\s*جد|very\s*good", RegexOptions.IgnoreCase) ? "VeryGood"
                : Regex.IsMatch(v, @"جيد|good", RegexOptions.IgnoreCase) ? "Good"
                : Regex.IsMatch(v, @"مقبول|acceptable|fair", RegexOptions.IgnoreCase) ? "Acceptable"
                : null;
        }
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
            var date = ParseBirthDate(lines[i][(label.Index + label.Length)..]) ?? (i + 1 < lines.Count ? ParseBirthDate(lines[i + 1]) : null);
            if (date is not null) return date;
        }
        return null;
    }

    private static string? ParseBirthDate(string s)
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

    // ───────────────────────── governorate / city ─────────────────────────

    private static readonly Regex PlaceLabelRx = new(@"^(العنوان|عنوان\s*السكن|محل\s*الإقامة|محل\s*الاقامة|السكن|المحافظة|المدينة|الإقامة|الاقامة|address|city|governorate|location)\s*[:：\-]", Opt);

    private static readonly Dictionary<string, string> EnglishGovernorates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cairo"] = "القاهرة", ["giza"] = "الجيزة", ["alexandria"] = "الإسكندرية", ["port said"] = "بورسعيد", ["suez"] = "السويس",
        ["dakahlia"] = "الدقهلية", ["mansoura"] = "الدقهلية", ["sharqia"] = "الشرقية", ["sharkia"] = "الشرقية", ["zagazig"] = "الشرقية",
        ["qalyubia"] = "القليوبية", ["kafr el sheikh"] = "كفر الشيخ", ["gharbia"] = "الغربية", ["tanta"] = "الغربية", ["menofia"] = "المنوفية",
        ["monufia"] = "المنوفية", ["beheira"] = "البحيرة", ["ismailia"] = "الإسماعيلية", ["damietta"] = "دمياط", ["fayoum"] = "الفيوم",
        ["faiyum"] = "الفيوم", ["beni suef"] = "بني سويف", ["minya"] = "المنيا", ["assiut"] = "أسيوط", ["asyut"] = "أسيوط", ["sohag"] = "سوهاج",
        ["qena"] = "قنا", ["luxor"] = "الأقصر", ["aswan"] = "أسوان", ["red sea"] = "البحر الأحمر", ["hurghada"] = "البحر الأحمر",
        ["new valley"] = "الوادي الجديد", ["matrouh"] = "مطروح", ["north sinai"] = "شمال سيناء", ["south sinai"] = "جنوب سيناء",
    };

    private static void FindPlace(List<Line> lines, string? address, CvLookups lookups, CvReadDto dto)
    {
        if (lookups.Governorates.Count == 0) return;

        // Only where a place is written — a whole-text search would take "جامعة القاهرة" as Cairo.
        var candidates = new List<string>();
        if (address is not null) candidates.Add(address);
        candidates.AddRange(lines.Select(l => l.Text).Where(t => PlaceLabelRx.IsMatch(t)));
        // The contact lines at the top ("Cairo, Egypt") — not a university/school/company line.
        candidates.AddRange(lines.Take(8).Select(l => l.Text).Where(t => t.Length > 0 && !EmailRx.IsMatch(t) && !BirthLabelRx.IsMatch(t)
            && !Regex.IsMatch(t, @"جامع|كلي[ةه]|معهد|مدرس|شرك[ةه]|university|faculty|institute|school|company", RegexOptions.IgnoreCase)));

        foreach (var c in candidates)
        {
            var gov = lookups.Governorates.FirstOrDefault(g => ContainsWord(c, g.Name))
                ?? EnglishGovernorates.Where(kv => Regex.IsMatch(c, $@"\b{Regex.Escape(kv.Key)}\b", RegexOptions.IgnoreCase))
                    .Select(kv => lookups.Governorates.FirstOrDefault(g => Norm(g.Name) == Norm(kv.Value)))
                    .FirstOrDefault(g => g is not null);
            if (gov is null) continue;
            dto.Governorate = gov.Name;
            // A city named like its governorate ("الجيزة") only when no other city is written.
            dto.City = candidates.Select(x => gov.Cities.Where(city => ContainsWord(x, city))
                    .OrderBy(city => Norm(city) == Norm(gov.Name) ? 1 : 0).ThenByDescending(city => city.Length).FirstOrDefault())
                .FirstOrDefault(city => city is not null);
            return;
        }

        // No governorate written — a city that belongs to exactly one governorate gives both.
        if (address is null) return;
        var hits = lookups.Governorates
            .SelectMany(g => g.Cities.Where(city => city.Length >= 3 && ContainsWord(address, city)).Select(city => (g, city)))
            .ToList();
        if (hits.Count > 0 && hits.Select(h => h.g.Name).Distinct().Count() == 1)
        {
            var best = hits.OrderByDescending(h => h.city.Length).First();
            dto.Governorate = best.g.Name;
            dto.City = best.city;
        }
    }

    /// <summary>The name as a whole word, allowing the Arabic "ب"/"و"/"بال" stuck in front.</summary>
    private static bool ContainsWord(string haystack, string name)
    {
        var h = Norm(haystack);
        var n = Norm(name);
        if (n.Length < 2) return false;
        var alts = new List<string> { Regex.Escape(n) };
        if (n.StartsWith("ال")) alts.Add(Regex.Escape(n[2..]));
        return Regex.IsMatch(h, $@"(?<![\p{{L}}])(?:[وب]|بال|وال)?(?:{string.Join("|", alts)})(?![\p{{L}}])");
    }

    // ───────────────────────── job title ─────────────────────────

    private static readonly Regex JobTitleLabelRx = new(@"^(المسمى(\s*الوظيفي)?|الوظيفة(\s*(المطلوبة|الحالية))?|المهنة|job\s*title|position|desired\s*position|title)", Opt);

    private static readonly Dictionary<string, string> EnglishTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accountant"] = "محاسب", ["sales representative"] = "مندوب مبيعات", ["driver"] = "سائق", ["receptionist"] = "موظف استقبال",
        ["data entry"] = "مدخل بيانات", ["security guard"] = "فرد أمن", ["storekeeper"] = "أمين مخزن", ["civil engineer"] = "مهندس مدني",
        ["electrical engineer"] = "مهندس كهرباء", ["architect"] = "مهندس معماري", ["lawyer"] = "محامي", ["legal advisor"] = "مستشار قانوني",
        ["data analyst"] = "محلل بيانات", ["financial analyst"] = "محلل مالي", ["technical support"] = "أخصائي دعم فني", ["site engineer"] = "مهندس موقع",
    };

    private static void FindJobTitle(List<Line> lines, Dictionary<Section, List<Line>> sections, CvReadDto dto, CvLookups lookups)
    {
        if (lookups.JobTitles.Count == 0) return;
        var plain = lines.Select(l => l.Text).ToList();
        var candidates = new List<string>();
        if (LabelValue(plain, JobTitleLabelRx) is { } labelled) candidates.Add(labelled);
        // The line under the name is usually the title ("مريم سامي عزيز\nمحاسبة").
        var firstLines = plain.Where(t => t.Length > 0).Take(3).ToList();
        if (dto.FullName is not null && firstLines.Count > 1 && firstLines[0] == dto.FullName) candidates.Add(firstLines[1]);
        candidates.AddRange(dto.Experiences.Select(e => e.JobTitle).Where(t => t is not null)!);
        if (Join(Get(sections, Section.Summary), " ") is { } summary) candidates.Add(summary);

        foreach (var c in candidates)
        {
            var match = MatchTitle(c, lookups.JobTitles);
            if (match is null) continue;
            dto.JobTitle = match.Name;
            dto.JobTitleCategoryId = match.CategoryId;
            return;
        }
    }

    private static CvJobTitle? MatchTitle(string candidate, IReadOnlyList<CvJobTitle> titles)
    {
        foreach (var kv in EnglishTitles.OrderByDescending(kv => kv.Key.Length))
            if (Regex.IsMatch(candidate, $@"\b{Regex.Escape(kv.Key)}\b", RegexOptions.IgnoreCase))
            {
                candidate += " " + kv.Value;
                break;
            }

        var c = TitleNorm(candidate);
        if (c.Length < 3) return null;
        var exact = titles.FirstOrDefault(t => TitleNorm(t.Name) == c);
        if (exact is not null) return exact;
        // The longest list title written inside the candidate ("محاسب" in "محاسبة في شركة النور").
        var inside = titles
            .Select(t => (t, names: t.Name.Split('/').Select(TitleNorm).Where(n => n.Length >= 3)))
            .Where(x => x.names.Any(n => Regex.IsMatch(c, $@"(?<![\p{{L}}]){Regex.Escape(n)}(?![\p{{L}}])")))
            .OrderByDescending(x => TitleNorm(x.t.Name).Length)
            .Select(x => x.t)
            .FirstOrDefault();
        if (inside is not null) return inside;

        // A short title that only starts the list's titles ("محاسب" → "محاسب عام", the shortest).
        if (c.Split(' ').Length > 3) return null;
        return titles
            .Where(t => TitleNorm(t.Name).StartsWith(c + " ", StringComparison.Ordinal))
            .OrderBy(t => t.Name.Length)
            .FirstOrDefault();
    }

    /// <summary>Arabic spelling differences ignored, and the feminine ending ("محاسبة" = "محاسب").</summary>
    private static string TitleNorm(string s) =>
        string.Join(' ', Norm(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 3 && w.EndsWith('ه') ? w[..^1] : w));

    // ───────────────────────── education ─────────────────────────

    private static readonly Regex PostgraduateRx = new(@"ماجستير|ماجيستير|دكتوراه|دكتوراة|دبلوم[ةه]?\s*(ال)?دراسات\s*عليا|تمهيدي\s*ماجستير|\bmaster|\bm\.?\s?sc\b|\bmba\b|\bph\.?\s?d\b|doctorate|postgraduate", Opt);
    private static readonly Regex HigherRx = new(@"بكالوريوس|بكالريوس|ليسانس|كلية(?!\s*تكنولوجي)|جامعة|معهد\s*عال[يى]|\bbachelor|\bb\.?\s?sc\b|\bb\.?\s?com\b|\bb\.?\s?a\b|faculty|university|higher\s*institute", Opt);
    private static readonly Regex PostIntermediateRx = new(@"فوق\s*(ال)?متوسط|معهد(?!\s*عال)|كلية\s*تكنولوجي|دبلوم[ةه]?\s*(ال)?خمس\s*سنوات|دبلوم[ةه]?\s*5\s*سنوات|technical\s*institute|two[-\s]year", Opt);
    private static readonly Regex IntermediateRx = new(@"دبلوم[ةه]?\s*(فني\s*|فنى\s*)?(صناعي|صناعى|تجاري|تجارى|زراعي|زراعى|فندقي|فندقى|سياحة\s*وفنادق|متوسط)|(ثانوي[ةه]?|مدرس[ةه]|الثانوي[ةه]?)\s*(ال)?(صناعي[ةه]?|تجاري[ةه]?|زراعي[ةه]?|فندقي[ةه]?)|(industrial|commercial|agricultural|technical)\s*(secondary|diploma|school)", Opt);
    private static readonly Regex BasicRx = new(@"ثانوي[ةه]?\s*عام[ةه]?|الثانوي[ةه]?\s*العام[ةه]?|high\s*school|secondary\s*school|general\s*secondary|إعدادي[ةه]?|اعدادي[ةه]?|preparatory|ابتدائي[ةه]?|primary\s*school", Opt);

    private static void FindEducation(List<Line> lines, CvReadDto dto)
    {
        var all = string.Join("\n", lines.Select(l => l.Text));
        if (PostgraduateRx.IsMatch(all)) dto.EducationLevel = "Postgraduate";
        else if (HigherRx.IsMatch(all)) dto.EducationLevel = "Higher";
        else if (PostIntermediateRx.IsMatch(all)) dto.EducationLevel = "PostIntermediate";
        else if (IntermediateRx.IsMatch(all)) dto.EducationLevel = "Intermediate";
        else if (BasicRx.IsMatch(all)) dto.EducationLevel = "Basic";
        else return;

        switch (dto.EducationLevel)
        {
            case "Basic":
                dto.BasicEducationStage = Regex.IsMatch(all, @"ثانوي|high\s*school|secondary", RegexOptions.IgnoreCase) ? "Secondary"
                    : Regex.IsMatch(all, @"إعدادي|اعدادي|preparatory", RegexOptions.IgnoreCase) ? "Preparatory" : "Primary";
                break;
            case "Intermediate":
                dto.IntermediateEducationTrack =
                    Regex.IsMatch(all, @"صناع|industrial", RegexOptions.IgnoreCase) ? "Industrial"
                    : Regex.IsMatch(all, @"تجار|commercial", RegexOptions.IgnoreCase) ? "Commercial"
                    : Regex.IsMatch(all, @"زراع|agricultural", RegexOptions.IgnoreCase) ? "Agricultural"
                    : Regex.IsMatch(all, @"فندق|فنادق|hotel", RegexOptions.IgnoreCase) ? "Hotel" : null;
                break;
            case "PostIntermediate":
                dto.PostIntermediateType = Regex.IsMatch(all, @"خمس\s*سنوات|5\s*سنوات|five[-\s]year", RegexOptions.IgnoreCase) ? "Diploma5Years" : "InstituteOrCollege2Years";
                var line = lines.Select(l => l.Text).FirstOrDefault(t => PostIntermediateRx.IsMatch(t));
                if (line is not null) dto.PostIntermediateDetail = Cap(StripYears(line), 200);
                break;
            default:
                FindHigherEducation(lines.Select(l => l.Text).ToList(), dto);
                break;
        }
    }

    private static void FindHigherEducation(List<string> lines, CvReadDto dto)
    {
        var all = string.Join("\n", lines);
        const string stop = @"(?=\s*(?:[،,\-–|(\n]|جامعة|بتقدير|تقدير|دفعة|سنة|عام|\d{4}|$))";

        var faculty = Regex.Match(all, @"كلي[ةه]\s+(?<v>[\p{L}\s]+?)" + stop, RegexOptions.IgnoreCase);
        if (!faculty.Success) faculty = Regex.Match(all, @"(?:بكالوريوس|بكالريوس|ليسانس|ماجستير|دكتوراه)\s+(?:في\s+)?(?<v>[\p{L}\s]+?)" + stop, RegexOptions.IgnoreCase);
        if (!faculty.Success) faculty = Regex.Match(all, @"faculty\s+of\s+(?<v>[\p{L}\s&]+?)(?=\s*(?:[,\-–|(\n]|university|\d{4}|$))", RegexOptions.IgnoreCase);
        if (!faculty.Success) faculty = Regex.Match(all, @"bachelor(?:'s)?\s*(?:degree\s*)?(?:of|in)\s+(?<v>[\p{L}\s&]+?)(?=\s*(?:[,\-–|(\n]|\bin\b|university|\d{4}|$))", RegexOptions.IgnoreCase);
        if (faculty.Success) dto.FacultyName = Cap(faculty.Groups["v"].Value.Trim(), 200);
        else if (Regex.Match(all, @"\bb\.?\s?(com|sc|a)\b", RegexOptions.IgnoreCase) is { Success: true } abbr)
            dto.FacultyName = abbr.Groups[1].Value.ToLowerInvariant() switch { "com" => "Commerce", "sc" => "Science", _ => "Arts" };

        var spec = Regex.Match(all, @"(?:قسم|شعب[ةه]|تخصص|major|specialization|department)\s*[:：\-]?\s*(?<v>[\p{L}\s&]+?)(?=\s*(?:[،,\-–|(\n]|جامعة|university|بتقدير|تقدير|دفعة|\d{4}|$))", RegexOptions.IgnoreCase);
        if (!spec.Success) spec = Regex.Match(all, @"\b(?:b\.?\s?\w+|bachelor[^\n,]*?)\s+in\s+(?<v>[\p{L}\s&]+?)(?=\s*(?:[,\-–|(\n]|university|\d{4}|$))", RegexOptions.IgnoreCase);
        if (spec.Success) dto.Specialization = Cap(spec.Groups["v"].Value.Trim(), 200);

        var uni = Regex.Match(all, @"(?<v>جامع[ةه]\s+[\p{L}\s]+?)" + stop.Replace("جامعة|", string.Empty), RegexOptions.IgnoreCase);
        if (!uni.Success) uni = Regex.Match(all, @"(?<v>(?:[A-Z][\p{L}&.\-]*\s+){1,4}University(?:\s+(?:of|in)\s+[A-Z][\p{L}\-]*(?:\s+[A-Z][\p{L}\-]*)?)?|University\s+of\s+[A-Z][\p{L}\-]*(?:\s+[A-Z][\p{L}\-]*)?)");
        if (uni.Success) dto.University = Cap(uni.Groups["v"].Value.Trim(), 200);

        var now = DateTime.UtcNow.Year;
        var labelled = Regex.Match(all, @"(?:سن[ةه]\s*التخرج|عام\s*التخرج|دفع[ةه]|graduation\s*year|class\s*of|graduated(?:\s*in)?)\s*[:：\-]?\s*(?<y>(?:19|20)\d{2})", RegexOptions.IgnoreCase);
        int? year = labelled.Success ? int.Parse(labelled.Groups["y"].Value) : null;
        if (year is null)
        {
            var eduLines = lines.Where(l => HigherRx.IsMatch(l) || PostgraduateRx.IsMatch(l));
            var years = eduLines.SelectMany(l => Regex.Matches(l, @"(?<!\d)(?:19|20)\d{2}(?!\d)").Select(m => int.Parse(m.Value))).ToList();
            if (years.Count > 0) year = years.Max();
        }
        if (year is { } y && y >= now - 60 && y <= now + 6) dto.GraduationYear = y;
    }

    private static string StripYears(string s) =>
        Regex.Replace(s, @"[،,\-–|(]*\s*(?:دفع[ةه]|سن[ةه])?\s*(?<!\d)(?:19|20)\d{2}(?!\d)\s*[)]*", " ").Trim(' ', '،', ',', '-', '–', '|');

    private static bool IsStudent(Dictionary<Section, List<Line>> sections, List<Line> lines)
    {
        var where = Get(sections, Section.Education).Concat(Get(sections, Section.Summary)).Concat(lines.Take(4)).Select(l => l.Text);
        return where.Any(t => Regex.IsMatch(t, @"(?<![\p{L}])(طالب|طالبة)(?![\p{L}])|\bstudent\b|\bundergraduate\b|expected\s*graduation|حتى\s*الآن\s*\(طالب", RegexOptions.IgnoreCase));
    }

    // ───────────────────────── computer skills ─────────────────────────

    private static readonly (string Name, Regex Rx)[] ComputerItems =
    [
        ("ICDL", new(@"\bICDL\b", Opt)), ("IC3", new(@"\bIC3\b", Opt)),
        ("Microsoft Office", new(@"(microsoft|ms)\s*office|برامج\s*(ال)?(أوفيس|اوفيس|الأوفيس|الاوفيس)|مايكروسوفت\s*أوفيس", Opt)),
        ("Word", new(@"\bWord\b|وورد|الوورد", RegexOptions.Compiled)), ("Excel", new(@"\bexcel\b|إكسل|اكسل|الإكسل|الاكسل", Opt)),
        ("PowerPoint", new(@"power\s*point|باوربوينت|باور\s*بوينت", Opt)), ("Outlook", new(@"\boutlook\b", Opt)),
        ("Access", new(@"\bMS\s*Access\b|\bAccess\b(?=\s*(,|،|$))", RegexOptions.Compiled)),
        ("Windows", new(@"\bwindows\b|ويندوز", Opt)), ("Internet", new(@"\binternet\b|الإنترنت|الانترنت|إنترنت|انترنت", Opt)),
        ("Photoshop", new(@"photoshop|فوتوشوب", Opt)), ("Illustrator", new(@"\billustrator\b", Opt)),
        ("AutoCAD", new(@"auto\s*cad|أوتوكاد|اوتوكاد", Opt)), ("Revit", new(@"\brevit\b", Opt)),
        ("SAP", new(@"\bSAP\b", RegexOptions.Compiled)), ("Oracle", new(@"\boracle\b", Opt)), ("ERP", new(@"\bERP\b", RegexOptions.Compiled)),
        ("QuickBooks", new(@"quick\s*books", Opt)), ("SQL", new(@"\bSQL\b", Opt)), ("Python", new(@"\bpython\b", Opt)),
        ("Java", new(@"\bjava\b", Opt)), ("JavaScript", new(@"\bjavascript\b", Opt)), ("HTML", new(@"\bHTML5?\b", Opt)),
        ("C#", new(@"(?<![\p{L}])C#", RegexOptions.Compiled)),
        ("كمبيوتر", new(@"كمبيوتر|الحاسب\s*(الآلي|الالي|الآلى|الالى)|الحاسوب|\bcomputer\b", Opt)),
    ];

    private static void FindComputerSkills(Dictionary<Section, List<Line>> sections, List<Line> lines, CvReadDto dto)
    {
        // Skills/courses sections, plus any line that talks about computers — not the whole CV
        // (a job description saying "prepared Word reports" isn't a skill list).
        var where = Get(sections, Section.Skills).Concat(Get(sections, Section.Courses))
            .Concat(lines.Where(l => Regex.IsMatch(l.Text, @"كمبيوتر|حاسب|computer|ICDL|office", RegexOptions.IgnoreCase)))
            .Select(l => l.Text).ToList();
        var found = ComputerItems.Where(i => where.Any(t => i.Rx.IsMatch(t))).Select(i => i.Name).ToList();
        if (found.Count == 0) return;
        dto.HasComputerSkills = true;
        // "كمبيوتر" alone says nothing more — only list it when nothing more specific was found.
        if (found.Count > 1) found.Remove("كمبيوتر");
        dto.ComputerSkillsDetail = Cap(string.Join("، ", found), 500);
    }

    // ───────────────────────── languages ─────────────────────────

    private static readonly (string Code, string Pattern)[] LanguageNames =
    [
        ("Arabic", @"العربي[ةه]|عربي|عربى|arabic"),
        ("English", @"الإنجليزي[ةه]|الانجليزي[ةه]|الإنكليزي[ةه]|الانكليزي[ةه]|إنجليزي|انجليزي|انجليزى|إنجليزى|english"),
        ("French", @"الفرنسي[ةه]|فرنساوي|فرنسي|french"),
        ("German", @"الألماني[ةه]|الالماني[ةه]|ألماني|الماني|german"),
        ("Italian", @"الإيطالي[ةه]|الايطالي[ةه]|إيطالي|ايطالي|italian"),
        ("Spanish", @"الإسباني[ةه]|الاسباني[ةه]|إسباني|اسباني|spanish"),
        ("Chinese", @"الصيني[ةه]|صيني|chinese|mandarin"),
        ("Russian", @"الروسي[ةه]|روسي|russian"),
        ("Turkish", @"التركي[ةه]|تركي|turkish"),
    ];

    private static readonly Regex AnyLanguageRx = new(
        @"(?<![\p{L}])(?:اللغ[ةه]\s+)?(?<name>" + string.Join("|", LanguageNames.Select(l => l.Pattern)) + @")(?![\p{L}])", Opt);

    private static List<CvLanguageDto> FindLanguages(Dictionary<Section, List<Line>> sections, List<Line> lines)
    {
        var result = new List<CvLanguageDto>();
        var inSection = Get(sections, Section.Languages).Select(l => l.Text).ToList();
        // Outside a languages section only a line that IS a language line ("اللغة الإنجليزية: جيد جدا").
        var elsewhere = lines.Select(l => l.Text).Where(t => Regex.IsMatch(t,
            @"^(اللغ[ةه]\s+)?(" + string.Join("|", LanguageNames.Select(l => l.Pattern)) + @")\s*[:：\-–(]", RegexOptions.IgnoreCase));

        foreach (var line in inSection.Concat(elsewhere))
        {
            var matches = AnyLanguageRx.Matches(line);
            if (matches.Count == 0)
            {
                // An unlisted language written in the languages section: "اليابانية: مبتدئ".
                var other = Regex.Match(line, @"^(?:اللغ[ةه]\s+)?(?<name>[\p{L}]{3,20})\s*[:：\-–(]\s*(?<level>.+)$");
                if (inSection.Contains(line) && other.Success && ParseLevel(other.Groups["level"].Value) is { } lvl && result.Count < 10)
                    result.Add(new CvLanguageDto { LanguageCode = "Other", OtherLanguageName = other.Groups["name"].Value, Level = lvl });
                continue;
            }
            for (var i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                var code = LanguageNames.First(l => Regex.IsMatch(m.Groups["name"].Value, $"^(?:{l.Pattern})$", RegexOptions.IgnoreCase)).Code;
                var end = i + 1 < matches.Count ? matches[i + 1].Index : line.Length;
                var level = ParseLevel(line[(m.Index + m.Length)..end]) ?? "Good";
                if (result.Any(r => r.LanguageCode == code)) continue;
                if (result.Count >= 10) break;
                result.Add(new CvLanguageDto { LanguageCode = code, Level = level });
            }
        }
        return result;
    }

    private static string? ParseLevel(string s)
    {
        if (Regex.IsMatch(s, @"جيد[ةه]?\s*جد|very\s*good|upper[-\s]?intermediate", RegexOptions.IgnoreCase)) return "VeryGood";
        if (Regex.IsMatch(s, @"ممتاز|اللغ[ةه]\s*(ال)?[أا]م|لغ[ةه]\s*[أا]م|الأم|native|mother\s*tongue|fluent|fluency|excellent|proficient|advanced|بطلاق[ةه]|طلاق[ةه]", RegexOptions.IgnoreCase)) return "Excellent";
        if (Regex.IsMatch(s, @"متوسط|مقبول|intermediate|fair|moderate|conversational", RegexOptions.IgnoreCase)) return "Fair";
        if (Regex.IsMatch(s, @"ضعيف|مبتدئ|basic|beginner|elementary|weak|limited", RegexOptions.IgnoreCase)) return "Weak";
        if (Regex.IsMatch(s, @"جيد|good", RegexOptions.IgnoreCase)) return "Good";
        return null;
    }

    // ───────────────────────── dates (experiences / courses) ─────────────────────────

    /// <summary>Month names only — any other word before a year ("النور 2019") is not part of the date.</summary>
    private static readonly string MonthAlt = string.Join("|", Months.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape));
    private static readonly string DatePart = @"(?:(?<![\p{L}])(?<mn>" + MonthAlt + @")\.?\s*,?\s*(?<y>(?:19|20)\d{2})|(?<mm>\d{1,2})\s*[\/\-.]\s*(?<y>(?:19|20)\d{2})|(?<y>(?:19|20)\d{2}))";
    private const string PresentWords = @"(?:حتى\s*)?(?:الآن|الان|الأن|حاليا|حالياً|للآن|للان|اليوم)|present|now|current(?:ly)?|today|till\s*now|to\s*date|ongoing";

    private static readonly Regex RangeRx = new(
        @"(?:(?:من|منذ|from|since)\s*)?(?<from>" + DatePart.Replace("<mn>", "<mn1>").Replace("<y>", "<y1>").Replace("<mm>", "<mm1>") + @")\s*" +
        @"(?:-|–|—|_|ـ|~|\bto\b|\btill\b|\buntil\b|إلى|الى|لـ|ل|حتى|:)\s*" +
        @"(?:(?<present>" + PresentWords + @")|(?<to>" + DatePart.Replace("<mn>", "<mn2>").Replace("<y>", "<y2>").Replace("<mm>", "<mm2>") + @"))", Opt);

    private static readonly Regex SinceRx = new(@"(?:منذ|since|من|from)\s*(?<from>" + DatePart + @")\s*(?:(?:حتى|till|until|to)\s*)?(?<present>" + PresentWords + @")?", Opt);

    private static (int Year, int? Month)? ReadDate(Match m, string y, string mn, string mm)
    {
        if (!m.Groups[y].Success) return null;
        var year = int.Parse(m.Groups[y].Value);
        int? month = null;
        if (m.Groups[mn].Success && Months.TryGetValue(m.Groups[mn].Value, out var mo)) month = mo;
        else if (m.Groups[mm].Success && int.TryParse(m.Groups[mm].Value, out var n) && n is >= 1 and <= 12) month = n;
        return (year, month);
    }

    private sealed record DateRange(DateOnly Start, DateOnly? End, int Index, int Length);

    private static DateRange? FindRange(string line)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var r = RangeRx.Match(line);
        if (r.Success)
        {
            var from = ReadDate(r, "y1", "mn1", "mm1");
            if (from is null) return null;
            var start = new DateOnly(from.Value.Year, from.Value.Month ?? 1, 1);
            DateOnly? end = null;
            if (!r.Groups["present"].Success)
            {
                var to = ReadDate(r, "y2", "mn2", "mm2");
                if (to is null) return null;
                end = new DateOnly(to.Value.Year, to.Value.Month ?? 12, 1);
                if (end > today) end = today;
            }
            if (start > today || (end is not null && end < start)) return null;
            return new DateRange(start, end, r.Index, r.Length);
        }

        var s = SinceRx.Match(line);
        if (s.Success && s.Groups["present"].Success && ReadDate(s, "y", "mn", "mm") is { } f)
        {
            var start = new DateOnly(f.Year, f.Month ?? 1, 1);
            if (start <= today) return new DateRange(start, null, s.Index, s.Length);
        }
        return null;
    }

    // ───────────────────────── experiences ─────────────────────────

    private static readonly Regex CompanyWordsRx = new(@"شرك[ةه]|مؤسس[ةه]|مصنع|مكتب|بنك|مصرف|مستشف[يى]|فندق|مدرس[ةه]|جامع[ةه]|هيئ[ةه]|وزار[ةه]|مجموع[ةه]|معرض|سوبر\s*ماركت|محل|صيدلي[ةه]|عياد[ةه]|\bco\b\.?|company|\bcorp|\bltd|\bllc|\binc\b|group|\bbank|hospital|hotel|school|factory|agency|holding|industries|\bs\.?a\.?e\b|international|store|market|pharmacy|solutions|logistics|trading", Opt);
    private static readonly Regex CompanyLabelRx = new(@"^(الشرك[ةه]|جه[ةه]\s*العمل|اسم\s*الشرك[ةه]|company|employer)\s*[:：\-]\s*(?<v>.+)$", Opt);
    private static readonly Regex TitleLabelRx = new(@"^(المسمى(\s*الوظيفي)?|الوظيف[ةه]|position|job\s*title|title|role)\s*[:：\-]\s*(?<v>.+)$", Opt);

    private sealed class Block
    {
        public List<string> Header { get; } = [];
        public List<string> Body { get; } = [];
        public DateRange? Dates { get; set; }
        public string? Company { get; set; }
        public string? Title { get; set; }
    }

    private static List<CvExperienceDto> FindExperiences(List<Line> lines)
    {
        var blocks = new List<Block>();
        Block? cur = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Text.Length == 0) continue;
            var range = FindRange(l.Text);
            var company = CompanyLabelRx.Match(l.Text);
            var title = TitleLabelRx.Match(l.Text);

            bool StartsNew()
            {
                if (cur is null) return true;
                if (range is not null) return cur.Dates is not null;
                if (company.Success) return cur.Company is not null || cur.Dates is not null;
                if (title.Success) return cur.Title is not null || cur.Dates is not null;
                // A header line (title/company) right above the next dates line.
                if (l.Bullet || cur.Dates is null) return false;
                // Only a line holding nothing but dates — "Accountant, Nile Co., 2016 - 2019" below a
                // description line is its own header, so the description isn't one.
                var next = NextText(lines, i + 1);
                var next2 = NextText(lines, i + 2);
                return IsPureDateLine(next)
                    || (next is not null && next.Length <= 80 && FindRange(next) is null && IsPureDateLine(next2));
            }

            if (StartsNew()) blocks.Add(cur = new Block());

            if (company.Success) { cur!.Company = company.Groups["v"].Value.Trim(); continue; }
            if (title.Success) { cur!.Title = title.Groups["v"].Value.Trim(); continue; }
            if (range is not null)
            {
                cur!.Dates = range;
                var rest = DateLeftover(l.Text, range);
                if (rest.Length > 0) cur.Header.Add(rest);
                continue;
            }
            if (cur!.Dates is null && !l.Bullet && cur.Header.Count < 2) cur.Header.Add(l.Text);
            else cur.Body.Add(l.Text);
        }

        var result = new List<CvExperienceDto>();
        foreach (var b in blocks.Take(10))
        {
            var (title, company, extra) = SplitHeader(b.Header);
            title = b.Title ?? title;
            company = b.Company ?? company;
            if (title is null && company is null) continue;
            var body = extra.Concat(b.Body).Where(t => t.Length > 0).ToList();
            result.Add(new CvExperienceDto
            {
                JobTitle = title is null ? null : Cap(title, 200),
                CompanyName = company is null ? null : Cap(company, 200),
                StartDate = b.Dates?.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                EndDate = b.Dates?.End?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IsCurrent = b.Dates is not null && b.Dates.End is null,
                Responsibilities = body.Count == 0 ? null : Cap(string.Join("\n", body), 2000),
            });
        }
        return result;
    }

    private static readonly Regex PeriodLabelRx = new(@"^(الفتر[ةه]|المد[ةه]|period|duration|dates?)\s*[:：\-]?\s*", Opt);

    private static string DateLeftover(string text, DateRange range) =>
        Clean(PeriodLabelRx.Replace(Clean(text.Remove(range.Index, range.Length)), string.Empty));

    private static bool IsPureDateLine(string? text) =>
        text is not null && FindRange(text) is { } r && DateLeftover(text, r).Length == 0;

    private static string? NextText(List<Line> lines, int i)
    {
        for (; i < lines.Count; i++) if (lines[i].Text.Length > 0) return lines[i].Text;
        return null;
    }

    private static string Clean(string s) =>
        Regex.Replace(s, @"\(\s*\)|\[\s*\]", " ").Trim(' ', '-', '–', '—', '|', ',', '،', ':', '(', ')', '.').Trim();

    /// <summary>"محاسب - شركة النور" / "Accountant at Nile Co." / two lines → (title, company, leftovers).</summary>
    private static (string? Title, string? Company, List<string> Extra) SplitHeader(List<string> header)
    {
        var parts = header.Select(Clean).Where(h => h.Length > 0).ToList();
        if (parts.Count == 0) return (null, null, []);

        var first = parts[0];
        var connector = Regex.Match(first, @"\s+(?:at|في|لدى|لدي|ب|with|@)\s+(?=\S)|\s+(?=بشرك[ةه]\s)", RegexOptions.IgnoreCase);
        if (connector.Success)
        {
            var left = Clean(first[..connector.Index]);
            var right = Clean(first[(connector.Index + connector.Length)..]);
            if (right.StartsWith("بشرك")) right = right[1..];
            if (left.Length > 0 && right.Length > 0) return (left, right, parts.Skip(1).ToList());
        }

        var split = Regex.Split(first, @"\s+[-–—|]\s+|\s*[|،,]\s*").Select(Clean).Where(p => p.Length > 0).ToList();
        if (split.Count >= 2)
        {
            var (a, b) = (split[0], split[1]);
            var extra = split.Skip(2).Concat(parts.Skip(1)).ToList();
            return CompanyWordsRx.IsMatch(a) && !CompanyWordsRx.IsMatch(b) ? (b, a, extra) : (a, b, extra);
        }

        if (parts.Count >= 2)
        {
            var (a, b) = (parts[0], parts[1]);
            var extra = parts.Skip(2).ToList();
            return CompanyWordsRx.IsMatch(a) && !CompanyWordsRx.IsMatch(b) ? (b, a, extra) : (a, b, extra);
        }

        return CompanyWordsRx.IsMatch(first) ? (null, first, []) : (first, null, []);
    }

    private static int ExperienceMonths(CvExperienceDto e)
    {
        if (e.StartDate is null) return 0;
        var start = DateOnly.ParseExact(e.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var end = e.EndDate is null ? DateOnly.FromDateTime(DateTime.UtcNow) : DateOnly.ParseExact(e.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Math.Max(0, (end.Year - start.Year) * 12 + end.Month - start.Month + 1);
    }

    // ───────────────────────── courses ─────────────────────────

    private static List<CvCourseDto> FindCourses(List<Line> lines)
    {
        var result = new List<CvCourseDto>();
        foreach (var l in lines)
        {
            var t = l.Text;
            if (t.Length < 3 || !Regex.IsMatch(t, @"\p{L}{2}")) continue;

            // "الجهة: X" right under a course is that course's place.
            var place = Regex.Match(t, @"^(الجه[ةه]|المكان|مكان\s*الحصول|institution|provider|organization|issued\s*by)\s*[:：\-]\s*(?<v>.+)$", RegexOptions.IgnoreCase);
            if (place.Success)
            {
                if (result.Count > 0) result[^1].Institution = Cap(place.Groups["v"].Value.Trim(), 200);
                continue;
            }
            if (result.Count >= 15) break;

            var course = new CvCourseDto
            {
                Kind = Regex.IsMatch(t, @"شهاد[ةه]|certificat|certified|\bcertification\b", RegexOptions.IgnoreCase) ? "Certificate" : "Training",
            };

            var grade = Regex.Match(t, @"(?:بتقدير|تقدير|grade|score)\s*[:：]?\s*(?<v>[^،,|\-–()]+)", RegexOptions.IgnoreCase);
            if (grade.Success)
            {
                course.Grade = Cap(grade.Groups["v"].Value.Trim(), 200);
                t = t.Remove(grade.Index, grade.Length);
            }

            var date = Regex.Match(t, @"(?:(?<mn>[\p{L}]{3,9})\.?\s*,?\s*)?(?<!\d)(?<y>(?:19|20)\d{2})(?!\d)");
            if (date.Success)
            {
                var y = int.Parse(date.Groups["y"].Value);
                if (y >= 1950 && y <= DateTime.UtcNow.Year + 1)
                {
                    course.AchievedYear = y;
                    if (date.Groups["mn"].Success && Months.TryGetValue(date.Groups["mn"].Value, out var mo)) course.AchievedMonth = mo;
                }
                t = date.Groups["mn"].Success && course.AchievedMonth is null ? t.Remove(date.Groups["y"].Index, date.Groups["y"].Length) : t.Remove(date.Index, date.Length);
            }

            var titleLabel = Regex.Match(t, @"^(اسم\s*(الدور[ةه]|الكورس)|course|title)\s*[:：\-]\s*", RegexOptions.IgnoreCase);
            if (titleLabel.Success) t = t[titleLabel.Length..];

            var parts = Regex.Split(t, @"\s+[-–—|]\s+|\s*[|،,]\s*|\s+(?:من|في|لدى|at|from|by)\s+|\(|\)").Select(Clean).Where(p => p.Length > 1).ToList();
            if (parts.Count == 0) continue;
            course.Title = Cap(parts[0], 200)!;
            if (parts.Count > 1) course.Institution = Cap(parts[1], 200);
            result.Add(course);
        }
        return result;
    }

    // ───────────────────────── skills (unchanged since 2026-12-16) ─────────────────────────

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
                    if (HeadingOf(l, out _) is not null || SkillsHeadingRx.IsMatch(l)) break;
                    // "اللغة الإنجليزية: جيد جدا" under "المهارات واللغات" is a language, not a skill.
                    if (Regex.IsMatch(l, @"^(اللغة|لغة|english|arabic|french|german)\b.*[:：]", RegexOptions.IgnoreCase)) continue;
                    items.Add(l);
                }
            }
            var skills = string.Join("، ", items.Select(s => s.Trim().TrimEnd('.', '،', ',')).Where(s => s.Length > 0));
            if (skills.Length > 0) return skills.Length > 1000 ? skills[..1000] : skills;
        }
        return null;
    }

    // ───────────────────────── helpers ─────────────────────────

    private static string? Cap(string? s, int max) => s is null ? null : s.Length > max ? s[..max].Trim() : s;

    /// <summary>For matching only: Arabic letter variants folded, lower case, single spaces.</summary>
    private static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
        {
            if (ch is 'ـ' || (ch >= 'ً' && ch <= 'ْ')) continue; // tatweel, harakat
            sb.Append(ch switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                _ => char.IsLetterOrDigit(ch) ? ch : ' ',
            });
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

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

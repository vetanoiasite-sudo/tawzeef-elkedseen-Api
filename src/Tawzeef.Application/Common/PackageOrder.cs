namespace Tawzeef.Application.Common;

/// <summary>Confirmed 2026-12-16 (product owner): an office's packages keep their order — a higher
/// level is never cheaper, shorter or with fewer CVs than the one below it (equal is fine).
/// Out of order, upgrading to the "higher" package cost nothing (Amount = max(0, new - paid)).
/// No CV limit means unlimited, the most.</summary>
public static class PackageOrder
{
    public sealed record Terms(string Name, decimal Price, string Currency, int DurationDays, int? CvViewLimit = null);

    /// <summary>One message listing every problem, or null when the edited package fits between
    /// its neighbours. withCvs: job-ad packages only (commercial ones have no CV limit).</summary>
    public static string? Check(Terms edited, Terms? lower, Terms? higher, bool withCvs)
    {
        var problems = new List<string>();
        if (lower is not null)
        {
            if (edited.Price < lower.Price)
                problems.Add($"السعر مينفعش يكون أقل من سعر «{lower.Name}» ({lower.Price:0.##} {lower.Currency}).");
            if (edited.DurationDays < lower.DurationDays)
                problems.Add($"المدة مينفعش تكون أقل من مدة «{lower.Name}» ({lower.DurationDays} يوم).");
            if (withCvs && Cvs(edited) < Cvs(lower))
                problems.Add($"عدد الـ CVs مينفعش يكون أقل من «{lower.Name}» ({CvsText(lower)}).");
        }
        if (higher is not null)
        {
            if (edited.Price > higher.Price)
                problems.Add($"السعر مينفعش يكون أكتر من سعر «{higher.Name}» ({higher.Price:0.##} {higher.Currency}).");
            if (edited.DurationDays > higher.DurationDays)
                problems.Add($"المدة مينفعش تكون أكتر من مدة «{higher.Name}» ({higher.DurationDays} يوم).");
            if (withCvs && Cvs(edited) > Cvs(higher))
                problems.Add($"عدد الـ CVs مينفعش يكون أكتر من «{higher.Name}» ({CvsText(higher)}).");
        }
        return problems.Count == 0
            ? null
            : "الباقة الأعلى لازم تكون قد اللي تحتها أو أكتر. " + string.Join(" ", problems);
    }

    private static long Cvs(Terms t) => t.CvViewLimit ?? long.MaxValue;
    private static string CvsText(Terms t) => t.CvViewLimit is { } n ? n.ToString() : "غير محدود";
}

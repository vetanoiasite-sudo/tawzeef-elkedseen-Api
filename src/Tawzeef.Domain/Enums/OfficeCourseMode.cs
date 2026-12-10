namespace Tawzeef.Domain.Enums;

/// <summary>El-Kedseen 2026-12-10: how an office course is given (OfficeCourse).</summary>
public enum OfficeCourseMode : byte
{
    Online = 0,
    Onsite = 1,
    Hybrid = 2,
}

/// <summary>El-Kedseen 2026-12-10: Draft = only the office sees it; Published = on the public
/// "الكورسات" section; Cancelled = still opens (marked "اتلغى") but leaves the list.</summary>
public enum OfficeCourseStatus : byte
{
    Draft = 0,
    Published = 1,
    Cancelled = 2,
}

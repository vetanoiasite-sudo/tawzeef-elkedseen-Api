using System.Globalization;

namespace Tawzeef.Application.Common;

/// <summary>Formats a date/time for a notification message body — confirmed 2026-12-02: a
/// Notification's Message is a plain stored string, rendered to the user exactly as written at
/// creation time (never reformatted client-side later), so it has to already read naturally in
/// Arabic here. Egyptian-colloquial month/day names (ar-EG), not the raw sortable
/// "yyyy-MM-dd HH:mm" format several notification call sites used before this existed.
/// Confirmed 2026-12-03: values are stored in UTC, so they're converted to Egypt time first —
/// the interview notification/email/reminder used to state the time 2–3 hours early.</summary>
public static class ArabicDateFormatter
{
    private static readonly CultureInfo ArEg = CultureInfo.GetCultureInfo("ar-EG");

    public static string FormatDateTime(DateTime value) =>
        EgyptTime.FromUtc(value).ToString("d MMMM yyyy، h:mm tt", ArEg);

    /// <summary>A day only ("10 ديسمبر 2026") — e.g. a hire's start date (2026-12-09).</summary>
    public static string FormatDate(DateTime value) =>
        (value.Kind == DateTimeKind.Utc && value.TimeOfDay != TimeSpan.Zero ? EgyptTime.FromUtc(value) : value).ToString("d MMMM yyyy", ArEg);
}

/// <summary>Egypt's wall-clock time (Africa/Cairo, DST-aware) for anything a person reads or any
/// calendar boundary they mean ("this month") — storage stays UTC.</summary>
public static class EgyptTime
{
    private static readonly TimeZoneInfo Zone = ResolveZone();

    private static TimeZoneInfo ResolveZone()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Utc;
    }

    /// <summary>A UTC (or kind-less, treated as UTC) instant → Egypt local time.</summary>
    public static DateTime FromUtc(DateTime value) =>
        TimeZoneInfo.ConvertTimeFromUtc(
            value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc),
            Zone);

    /// <summary>An Egypt wall-clock time → the UTC instant.</summary>
    public static DateTime ToUtc(DateTime egyptLocal) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(egyptLocal, DateTimeKind.Unspecified), Zone);

    public static DateTime Now => FromUtc(DateTime.UtcNow);
}

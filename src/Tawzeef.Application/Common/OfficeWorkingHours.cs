using Tawzeef.Domain.Entities.Offices;

namespace Tawzeef.Application.Common;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): the office reviews files, documents, ads, complaints and
/// suggestions only during its working hours (EmploymentOffice.WorkingHoursStart/End, Egypt time,
/// every day). Sending outside them is allowed — the page just warns that review waits for the
/// next working hours. Decided here on the server, so a wrong phone clock can't change it.
/// </summary>
public static class OfficeWorkingHours
{
    public static bool IsValid(int start, int end) => start is >= 0 and <= 23 && end is >= 1 and <= 24 && start < end;

    public static bool IsOpen(EmploymentOffice office, DateTime utcNow)
    {
        var egypt = EgyptTime.FromUtc(utcNow);
        var minutes = egypt.Hour * 60 + egypt.Minute;
        return minutes >= office.WorkingHoursStart * 60 && minutes < office.WorkingHoursEnd * 60;
    }

    /// <summary>When review starts again (UTC): today's start if it's still before it, otherwise
    /// tomorrow's. Null while the office is open.</summary>
    public static DateTime? NextOpenUtc(EmploymentOffice office, DateTime utcNow)
    {
        if (IsOpen(office, utcNow)) return null;
        var egypt = EgyptTime.FromUtc(utcNow);
        var todayStart = egypt.Date.AddHours(office.WorkingHoursStart);
        return EgyptTime.ToUtc(egypt < todayStart ? todayStart : todayStart.AddDays(1));
    }
}

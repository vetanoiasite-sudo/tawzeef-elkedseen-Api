using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.Offices;

public class OfficeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ArName { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>EmploymentOffice.PaymentContactPhone's doc comment.</summary>
    public string? PaymentContactPhone { get; set; }

    /// <summary>EmploymentOffice.WorkingHoursStart/End's doc comment (El-Kedseen 2026-12-10).</summary>
    public int WorkingHoursStart { get; set; }
    public int WorkingHoursEnd { get; set; }

    public string Status { get; set; } = string.Empty;

    /// <summary>A relative API path (e.g. /api/offices/{id}/logo), never the raw storage key —
    /// null when no logo has been uploaded yet. The endpoint it points to is [AllowAnonymous]
    /// (same reasoning as EmployerProfileDto.LogoUrl).</summary>
    public string? LogoUrl { get; set; }
}

/// <summary>What the public registration dropdown gets — nothing beyond name/city/logo (API_DOCUMENTATION.md §3.2).</summary>
public class PublicOfficeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? LogoUrl { get; set; }
}

/// <summary>Mirrors Employers/EmployerProfileDtos.cs's EmployerDocumentFileDto — same "stream
/// straight through IFileStorage" pattern, reused here for an office's logo file.</summary>
public class OfficeLogoFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

/// <summary>Code is immutable once an office exists — it's the tenant key other records link to.</summary>
public class UpdateOfficeDto
{
    [Required(ErrorMessage = "اسم المكتب مطلوب."), MaxLength(200, ErrorMessage = "اسم المكتب طويل أكتر من اللازم.")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(200, ErrorMessage = "اسم المكتب بالعربية طويل أكتر من اللازم.")]
    public string? ArName { get; set; }

    [MaxLength(300, ErrorMessage = "العنوان طويل أكتر من اللازم.")]
    public string? Address { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المحافظة طويل أكتر من اللازم.")]
    public string? Governorate { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المدينة طويل أكتر من اللازم.")]
    public string? City { get; set; }

    [MaxLength(30, ErrorMessage = "رقم التليفون طويل أكتر من اللازم.")]
    public string? Phone { get; set; }

    [MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده غير صالح.")]
    public string? Email { get; set; }

    /// <summary>EmploymentOffice.PaymentContactPhone's doc comment.</summary>
    [MaxLength(30, ErrorMessage = "رقم التليفون طويل أكتر من اللازم.")]
    public string? PaymentContactPhone { get; set; }
}

/// <summary>El-Kedseen, 2026-12-10: the office's working hours and whether it's inside them right now
/// (Egypt time, decided on the server — OfficeWorkingHours). Public: every page that sends something
/// for review warns when it isn't.</summary>
public class OfficeWorkingHoursDto
{
    public int StartHour { get; set; }
    public int EndHour { get; set; }
    public bool IsOpenNow { get; set; }

    /// <summary>When review starts again (UTC) — null while open.</summary>
    public DateTime? NextOpenAt { get; set; }
}

/// <summary>Set by the service manager (مدير الخدمة) only. Whole hours: start 0–23, end 1–24
/// (24 = midnight), start before end.</summary>
public class UpdateOfficeWorkingHoursDto
{
    public int StartHour { get; set; }
    public int EndHour { get; set; }
}

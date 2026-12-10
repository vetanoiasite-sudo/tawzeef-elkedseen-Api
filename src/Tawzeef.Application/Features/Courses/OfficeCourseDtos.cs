using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Courses;

/// <summary>El-Kedseen 2026-12-10: one office course (OfficeCourse's doc comment) — the same shape
/// for the public page and the office's own screens.</summary>
public class OfficeCourseDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public string? WhatYouLearn { get; set; }
    public string? TargetAudience { get; set; }
    public string? Requirements { get; set; }
    public string? InstructorName { get; set; }
    public string? InstructorBio { get; set; }
    public string Mode { get; set; } = string.Empty;
    public string? Location { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? ScheduleText { get; set; }
    public string? DurationText { get; set; }
    public DateOnly? RegistrationDeadline { get; set; }
    public decimal? Price { get; set; }
    public string? PriceNote { get; set; }
    public int? Seats { get; set; }
    public bool HasCertificate { get; set; }
    public string? ContactPhone { get; set; }
    public string? RegistrationUrl { get; set; }

    /// <summary>Draft / Published / Cancelled.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>What a visitor sees: Open (التسجيل مفتوح), RegistrationClosed, Running (شغال
    /// دلوقتي), Ended (خلص), Cancelled, or Draft — decided by Egypt's today.</summary>
    public string PublicState { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public string? CoverImageUrl { get; set; }
    public List<OfficeCourseImageDto> Images { get; set; } = [];
}

public class OfficeCourseImageDto
{
    public Guid Id { get; set; }
    /// <summary>Public API path (AllowAnonymous).</summary>
    public string Url { get; set; } = string.Empty;
}

/// <summary>Create / edit (full replace). Publishing needs a contact phone or a registration link.</summary>
public class SaveOfficeCourseDto
{
    [Required(ErrorMessage = "اسم الكورس مطلوب."), MaxLength(200, ErrorMessage = "اسم الكورس طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    public Guid? CategoryId { get; set; }

    [MaxLength(500, ErrorMessage = "النبذة طويلة أكتر من اللازم.")]
    public string? Summary { get; set; }

    [MaxLength(4000, ErrorMessage = "التفاصيل طويلة أكتر من اللازم.")]
    public string? Description { get; set; }

    [MaxLength(3000, ErrorMessage = "\"هتتعلم إيه\" طويلة أكتر من اللازم.")]
    public string? WhatYouLearn { get; set; }

    [MaxLength(1000, ErrorMessage = "\"الكورس ده لمين\" طويلة أكتر من اللازم.")]
    public string? TargetAudience { get; set; }

    [MaxLength(1000, ErrorMessage = "الشروط طويلة أكتر من اللازم.")]
    public string? Requirements { get; set; }

    [MaxLength(200, ErrorMessage = "اسم المحاضر طويل أكتر من اللازم.")]
    public string? InstructorName { get; set; }

    [MaxLength(1000, ErrorMessage = "نبذة المحاضر طويلة أكتر من اللازم.")]
    public string? InstructorBio { get; set; }

    public OfficeCourseMode Mode { get; set; } = OfficeCourseMode.Onsite;

    [MaxLength(300, ErrorMessage = "المكان طويل أكتر من اللازم.")]
    public string? Location { get; set; }

    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }

    [MaxLength(300, ErrorMessage = "المواعيد طويلة أكتر من اللازم.")]
    public string? ScheduleText { get; set; }

    [MaxLength(200, ErrorMessage = "المدة طويلة أكتر من اللازم.")]
    public string? DurationText { get; set; }

    public DateOnly? RegistrationDeadline { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "السعر غير صحيح.")]
    public decimal? Price { get; set; }

    [MaxLength(300, ErrorMessage = "ملاحظة السعر طويلة أكتر من اللازم.")]
    public string? PriceNote { get; set; }

    [Range(1, 100_000, ErrorMessage = "عدد الأماكن غير صحيح.")]
    public int? Seats { get; set; }

    public bool HasCertificate { get; set; }

    [MaxLength(30, ErrorMessage = "رقم التواصل طويل أكتر من اللازم.")]
    public string? ContactPhone { get; set; }

    [MaxLength(1000, ErrorMessage = "اللينك طويل أكتر من اللازم.")]
    public string? RegistrationUrl { get; set; }
}

public class OfficeCourseQueryDto
{
    public string? Search { get; set; }
    public Guid? CategoryId { get; set; }
    public OfficeCourseMode? Mode { get; set; }

    /// <summary>Public page: also list courses that already ended.</summary>
    public bool IncludeEnded { get; set; }

    /// <summary>Office screen only.</summary>
    public OfficeCourseStatus? Status { get; set; }

    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 12;
}

public class OfficeCourseImageFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string ContentType { get; set; } = string.Empty;
}

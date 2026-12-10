using Tawzeef.Domain.Common;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Domain.Entities.Courses;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): a course the office announces — a public "الكورسات"
/// section everyone can see (visitors too). Registration happens OUTSIDE the platform: the course
/// carries a contact phone (call + WhatsApp) and/or a registration form link; there is no sign-up,
/// payment or attendance inside the system. Published by the office's "مسئول الكورسات"
/// (officecourses.manage). Not the job seeker's own "كورساتي" (JobSeekerCourse).
/// </summary>
public class OfficeCourse : IEntity
{
    public Guid Id { get; set; }
    public Guid OfficeId { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Optional field of work (JobCategory) — for filtering on the public page.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>One or two lines shown on the course card.</summary>
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public string? WhatYouLearn { get; set; }
    public string? TargetAudience { get; set; }
    public string? Requirements { get; set; }

    public string? InstructorName { get; set; }
    public string? InstructorBio { get; set; }

    public OfficeCourseMode Mode { get; set; } = OfficeCourseMode.Onsite;
    /// <summary>Where it takes place (onsite / hybrid).</summary>
    public string? Location { get; set; }

    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    /// <summary>Free text, e.g. "كل أحد وتلات من 6 لـ 8 مساءً".</summary>
    public string? ScheduleText { get; set; }
    /// <summary>Free text, e.g. "8 محاضرات — 16 ساعة".</summary>
    public string? DurationText { get; set; }
    public DateOnly? RegistrationDeadline { get; set; }

    /// <summary>Null = free.</summary>
    public decimal? Price { get; set; }
    /// <summary>e.g. "خصم 50% للطلبة" or what the price includes.</summary>
    public string? PriceNote { get; set; }
    public int? Seats { get; set; }
    public bool HasCertificate { get; set; }

    /// <summary>Shown with "اتصل" and "واتساب" buttons.</summary>
    public string? ContactPhone { get; set; }
    /// <summary>The registration form (e.g. Google Forms) — http/https only.</summary>
    public string? RegistrationUrl { get; set; }

    public OfficeCourseStatus Status { get; set; } = OfficeCourseStatus.Draft;
    public DateTime? PublishedAt { get; set; }

    /// <summary>When the "new course" notification went to the office's job seekers (once per
    /// course — CourseAnnouncements); null until the first publish is announced.</summary>
    public DateTime? AnnouncedAt { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<OfficeCourseImage> Images { get; set; } = new List<OfficeCourseImage>();
}

/// <summary>A course photo (poster, place, previous sessions…). SortOrder 0 = the cover.</summary>
public class OfficeCourseImage : IEntity
{
    public Guid Id { get; set; }
    public Guid CourseId { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public int SortOrder { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;
}

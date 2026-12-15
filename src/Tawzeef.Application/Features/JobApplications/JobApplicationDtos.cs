using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobApplications;

public class CreateJobApplicationDto
{
    [Required(ErrorMessage = "لازم تحدد الإعلان.")]
    public Guid JobAdvertisementId { get; set; }
}

public class JobApplicationIdDto
{
    public Guid Id { get; set; }
}

public class JobApplicationQueryDto
{
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

/// <summary>The Job Seeker's own "my applications" list — API_DOCUMENTATION.md §3.8.</summary>
public class MyApplicationListItemDto
{
    public Guid Id { get; set; }
    public Guid JobAdvertisementId { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public string EmployerDisplayName { get; set; } = string.Empty;
    public DateTime AppliedAt { get; set; }
    public string JobSeekerFacingStatus { get; set; } = string.Empty;
    public DateTime? WithdrawnAt { get; set; }
}

/// <summary>The Employer/office applicant list for one advertisement. Phone/Email/CvDownloadUrl
/// are omitted entirely (not nulled, not present) until RBAC_PERMISSIONS.md §5's payment gate
/// passes — office callers always get them (never payment-gated).</summary>
public class ApplicantListItemDto
{
    public Guid ApplicationId { get; set; }
    public string JobSeekerName { get; set; } = string.Empty;
    public DateTime AppliedAt { get; set; }
    public string EmployerFacingStatus { get; set; } = string.Empty;
    public DateTime? WithdrawnAt { get; set; }

    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>A relative, authenticated API path (GET /api/employer/applications/{id}/cv) —
    /// not a signed query-string token, since no such file-serving infrastructure exists yet in
    /// this codebase. Present only once the gate passes, same as Phone/Email.</summary>
    public string? CvDownloadUrl { get; set; }

    /// <summary>2026-12-15 (E2E): whether this office approved a CV for the applicant — the "عرض
    /// السيرة الذاتية" button only shows when true (it used to open onto a 404).</summary>
    public bool HasApprovedCv { get; set; }

    /// <summary>2026-12-09: how well the applicant fits this ad (JobMatchCalculator) — the list is
    /// sorted by it. Null only if the profile is gone.</summary>
    public int? MatchPercent { get; set; }
    public int? MatchedConditions { get; set; }
    public int? TotalConditions { get; set; }

    /// <summary>Whether the ad's payment is confirmed — before that the company can't record a
    /// contact result (2026-12-09).</summary>
    public bool IsAdPaid { get; set; }
}

public class UpdateApplicationOutcomeDto
{
    [Required(ErrorMessage = "النتيجة مطلوبة.")]
    public EmployerApplicationOutcome Outcome { get; set; }

    [MaxLength(1000, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }
}

public class CvFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

/// <summary>The employer's read-only view of one applicant's profile (2026-11-25 product
/// decision) — name/photo/job title/skills/career summary/education/years of experience are
/// always visible; Phone/Email/CvDownloadUrl follow the same payment gate as the applicant list
/// (RBAC_PERMISSIONS.md §5), omitted entirely until it passes. Deliberately never includes a
/// verification document (recommendation letter, national ID) — those stay office-only, same as
/// every other role's own documents never leaking sideways to another role.</summary>
public class ApplicantProfileDto
{
    public Guid ApplicationId { get; set; }
    public string JobSeekerName { get; set; } = string.Empty;
    public string? JobTitle { get; set; }
    public string? Skills { get; set; }
    public string? CareerSummary { get; set; }
    public string? Education { get; set; }
    public byte? YearsOfExperience { get; set; }

    // Structured job data from the registration wizard (confirmed 2026-12-03) — the legacy
    // free-text Education above is empty for every account registered since 2026-12-02.
    public string? CareerLevel { get; set; }
    public string? DetailedCareerLevel { get; set; }
    public bool HasComputerSkills { get; set; }
    public string? ComputerSkillsDetail { get; set; }
    public string? EducationLevel { get; set; }
    public string? BasicEducationStage { get; set; }
    public string? IntermediateEducationTrack { get; set; }
    public string? PostIntermediateType { get; set; }
    public string? PostIntermediateDetail { get; set; }
    public string? FacultyName { get; set; }
    public string? Specialization { get; set; }
    public string? University { get; set; }
    public short? GraduationYear { get; set; }
    public List<Tawzeef.Application.Features.JobSeekers.JobSeekerLanguageDto> Languages { get; set; } = [];
    public List<Tawzeef.Application.Features.JobSeekers.JobSeekerExperienceDto> Experiences { get; set; } = [];

    public bool HasPhoto { get; set; }
    public string EmployerFacingStatus { get; set; } = string.Empty;
    public DateTime AppliedAt { get; set; }

    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? CvDownloadUrl { get; set; }

    /// <summary>2026-12-15 (E2E): whether this office approved a CV for the applicant — the "عرض
    /// السيرة الذاتية" button only shows when true (it used to open onto a 404).</summary>
    public bool HasApprovedCv { get; set; }

    /// <summary>2026-12-09: how well the applicant fits this ad (JobMatchCalculator) — the list is
    /// sorted by it. Null only if the profile is gone.</summary>
    public int? MatchPercent { get; set; }
    public int? MatchedConditions { get; set; }
    public int? TotalConditions { get; set; }

    /// <summary>Whether the ad's payment is confirmed — before that the company can't record a
    /// contact result (2026-12-09).</summary>
    public bool IsAdPaid { get; set; }
}

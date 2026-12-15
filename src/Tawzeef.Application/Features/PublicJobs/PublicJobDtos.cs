using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.PublicJobs;

/// <summary>Anonymous search query — API_DOCUMENTATION.md §3.7. category/city are free-text
/// Contains filters, not lookup-table ids: DATABASE_DOCUMENTATION.md §7.1's JobCategory/City
/// tables are a proposed, not-yet-confirmed addition, so this follows the doc's own documented
/// fallback ("keep City/CategoryId as free text and build filters off a DISTINCT query").</summary>
public class JobSearchQueryDto
{
    public string? Keyword { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? Category { get; set; }
    /// <summary>2026-12-03: replaces the old employment-type filter — ads offering this shift.</summary>
    public WorkShift? WorkShift { get; set; }
    /// <summary>Free-text Contains match on the employer's public display name — same convention
    /// as City/Category above (no lookup table, no exact id match: a job seeker browsing doesn't
    /// know an employer's id).</summary>
    public string? EmployerName { get; set; }

    /// <summary>Only this office's ads — used by office data entry's "recommended jobs for a
    /// worker" (2026-12-08), since a worker can only apply through the office that approved them.</summary>
    public Guid? OfficeId { get; set; }

    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

/// <summary>Never includes employer contact info (BUSINESS_REQUIREMENTS.md §6.2).</summary>
public class JobListItemDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string EmployerDisplayName { get; set; } = string.Empty;
    public string? EmployerLogoUrl { get; set; }
    /// <summary>Confirmed 2026-11-24: every job ad must show which office it belongs to.</summary>
    public Guid OfficeId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Category { get; set; }
    /// <summary>2026-12-03: what the job card shows — minimum salary, shifts and benefit badges.</summary>
    public decimal? SalaryMin { get; set; }
    public string? RequiredExperience { get; set; }
    public List<string> WorkShifts { get; set; } = [];
    public bool SocialInsurance { get; set; }
    public bool HealthInsurance { get; set; }
    public bool TransportProvided { get; set; }
    public bool AccommodationProvided { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }

    /// <summary>JobMatchCalculator's result for the requesting job seeker — all three null for
    /// anyone without a job-seeker profile.</summary>
    public int? MatchPercent { get; set; }
    public int? MatchedConditions { get; set; }
    public int? TotalConditions { get; set; }
}

/// <summary>Home page "trust strip" — real counts, no fabricated numbers. Anonymous, cheap
/// (three COUNT queries), never includes anything identifying.</summary>
public class PublicPlatformStatsDto
{
    public int ActiveJobsCount { get; set; }
    public int ApprovedEmployersCount { get; set; }
    public int ApprovedJobSeekersCount { get; set; }
}

/// <summary>A city actually carried by at least one live ad — DISTINCT-over-free-text, same
/// documented fallback as City/Category filtering (this file's own JobSearchQueryDto doc
/// comment), used for the home page "browse by city" section instead of a static list.</summary>
public class CityCountDto
{
    public string City { get; set; } = string.Empty;
    public int JobCount { get; set; }
}

/// <summary>No employerEmail/employerPhone field at all — not a null one — API_DOCUMENTATION.md
/// §3.7: there must be nothing for a bug or devtools session to expose.</summary>
public class JobDetailsDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Address { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? Category { get; set; }
    public decimal? SalaryMin { get; set; }
    public JobAdTermsDto Terms { get; set; } = new();
    // No VacancyCount — never shown to a job seeker (only the employer and the office see it),
    // per explicit product decision. The employer/office DTOs in JobAdvertisementDtos.cs still
    // carry it.

    /// <summary>Confirmed 2026-12-02: drive the Match* fields below, but never block applying.</summary>
    public string? RequiredJobTitle { get; set; }
    public string? RequiredCareerLevel { get; set; }
    public string? RequiredDetailedCareerLevel { get; set; }
    public bool RequiredComputerSkills { get; set; }
    public string? RequiredEducationLevel { get; set; }
    public string? RequiredConscription { get; set; }
    public List<JobAdvertisementLanguageRequirementDto> RequiredLanguages { get; set; } = [];

    /// <summary>JobMatchCalculator's result for the requesting job seeker — all three null for
    /// anyone without a job-seeker profile.</summary>
    public int? MatchPercent { get; set; }
    public int? MatchedConditions { get; set; }
    public int? TotalConditions { get; set; }

    public string EmployerDisplayName { get; set; } = string.Empty;
    public string? EmployerLogoUrl { get; set; }
    /// <summary>Confirmed 2026-11-24: every job ad must show which office it belongs to.</summary>
    public Guid OfficeId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string ContactNote { get; set; } = "التواصل بيكون من خلال مكتب التوظيف بس.";
    /// <summary>Confirmed 2026-12-01: the requesting job seeker's own active (non-withdrawn)
    /// application id for this ad, when one exists — null for an anonymous caller, an employer
    /// viewing their own ad preview, or a job seeker who hasn't applied (or withdrew). Lets the
    /// frontend replace the "apply" button with a link to the existing application instead of
    /// letting the apply call fail with a "already applied" conflict.</summary>
    public Guid? MyApplicationId { get; set; }
}

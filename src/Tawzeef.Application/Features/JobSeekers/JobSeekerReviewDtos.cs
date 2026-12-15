using Tawzeef.Application.Common;
using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

/// <summary>The office-staff review queue — RBAC_PERMISSIONS.md §3's plain
/// jobseekers.view/.review/.approve/.reject codes, not the self-service "...own" verbs in
/// JobSeekerProfileDtos.cs. Detail view reuses JobSeekerProfileDto — a staff reviewer needs the
/// same fields a job seeker sees of their own profile.</summary>
public class JobSeekerReviewQueryDto
{
    public JobSeekerReviewStatus? ReviewStatus { get; set; }
    public string? Name { get; set; }
    /// <summary>2026-12-15 (UX review): one search box — name, mobile (any spelling, see
    /// EgyptianMobile), national ID or email.</summary>
    public string? Search { get; set; }
    public string? City { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

public class JobSeekerReviewListItemDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? City { get; set; }
    public string ReviewStatus { get; set; } = string.Empty;
    public DateTime LastUpdatedAt { get; set; }

    /// <summary>Same count as JobSeekerProfileDto.ValidComplaintCount — surfaced in the list too so
    /// the office can spot an accumulating case without opening every record.</summary>
    public int ValidComplaintCount { get; set; }
}

/// <summary>A required free-text reason — document/profile reject, suspend, and reinstate all
/// just need "why", nothing else.</summary>
public class ReasonDto
{
    [Required(ErrorMessage = "السبب مطلوب."), MaxLength(1000, ErrorMessage = "السبب طويل أكتر من اللازم.")]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>The office's own record of job seekers it approved who later self-reported (or were
/// office-recorded) finding a job — peppy-greeting-lighthouse.md's plan.</summary>
public class EmployedJobSeekerListItemDto
{
    public Guid JobSeekerId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public DateTime EmployedAt { get; set; }
    public DateTime? LeftJobAt { get; set; }
}

public class EmployedJobSeekersQueryDto
{
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

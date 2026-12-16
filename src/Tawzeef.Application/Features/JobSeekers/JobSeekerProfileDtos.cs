using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class JobSeekerDocumentDto
{
    public Guid Id { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ReviewStatus { get; set; } = string.Empty;
    public string? RejectionReason { get; set; }
    public DateTime UploadedAt { get; set; }

    /// <summary>Only ever populated on the response to uploading a Cv document, and only when the
    /// local text-heuristic parser (ICvParser) found something — never written to the profile by
    /// the upload itself, purely a suggestion the job seeker reviews/edits in the profile form
    /// before saving. Never a phone number or email, by construction (CvParser excludes any line
    /// matching either pattern from every heuristic).</summary>
    public string? SuggestedJobTitle { get; set; }
    public byte? SuggestedYearsOfExperience { get; set; }
}

/// <summary>Mirrors JobApplications/JobApplicationDtos.cs's CvFileDto — same "stream straight
/// through IFileStorage, no signed URL" pattern (RBAC_PERMISSIONS.md §4.4/§5).</summary>
public class JobSeekerDocumentFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

public class JobSeekerProfileDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string NationalId { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Education { get; set; }
    public byte? YearsOfExperience { get; set; }
    public string? Skills { get; set; }
    public string? CareerSummary { get; set; }
    public string? JobTitle { get; set; }

    /// <summary>The job seeker's own single preferred JobCategory — drives the "new ad in your
    /// field" notification once an office publishes a matching advertisement.</summary>
    public Guid? DesiredCategoryId { get; set; }

    public string? Gender { get; set; }
    public string? SocialStatus { get; set; }
    public string? ConscriptionStatus { get; set; }
    public string? ConscriptionServiceRating { get; set; }
    public string? ConscriptionExemptionReason { get; set; }
    public bool HasComputerSkills { get; set; }
    public string? ComputerSkillsDetail { get; set; }
    public string? CareerLevel { get; set; }
    public string? DetailedCareerLevel { get; set; }

    public string? EducationLevel { get; set; }
    public string? BasicEducationStage { get; set; }
    public string? IntermediateEducationTrack { get; set; }
    public string? PostIntermediateType { get; set; }
    public string? PostIntermediateDetail { get; set; }
    public string? FacultyName { get; set; }
    public string? Specialization { get; set; }
    public string? University { get; set; }
    public short? GraduationYear { get; set; }

    /// <summary>Whether a profile photo is set — never a raw URL (the photo is private, not
    /// public like a company logo); the frontend fetches it through the authenticated
    /// GET /api/jobseekers/me/photo (or the office's GET /api/office/job-seekers/{id}/photo).</summary>
    public bool HasPhoto { get; set; }

    /// <summary>Changes on every new upload — the frontend re-fetches the photo when it changes.</summary>
    public string? PhotoVersion { get; set; }

    /// <summary>WORKFLOWS_AND_STATE_MACHINES.md §10.3 — count of complaints against this profile
    /// the office has confirmed Valid (RBAC_PERMISSIONS.md §0 item 5: only Valid ones count,
    /// cumulative, no time window). Office-review visibility only: always 0 on the self-service
    /// GET /api/jobseekers/me response, which reuses this same DTO.</summary>
    public int ValidComplaintCount { get; set; }

    /// <summary>Populated only when a specific office is reviewing this profile
    /// (JobSeekerReviewService.GetByIdAsync) — that office's own status. Null on the self-service
    /// GET /api/jobseekers/me response, which reuses this same DTO; the job seeker's own statuses
    /// across every office are GET /api/jobseekers/me/offices instead (JobSeekerOfficeStatusDto).</summary>
    public JobSeekerOfficeStatusDto? OfficeApplication { get; set; }

    public List<JobSeekerDocumentDto> Documents { get; set; } = [];

    /// <summary>Populated only on the office's review detail (JobSeekerReviewService.GetByIdAsync)
    /// so the reviewer sees the same languages/experiences the job seeker entered (confirmed
    /// 2026-12-03). Null elsewhere — the job seeker reads their own via /me/languages and
    /// /me/experiences.</summary>
    public List<JobSeekerLanguageDto>? Languages { get; set; }
    public List<JobSeekerExperienceDto>? Experiences { get; set; }
    /// <summary>Office review detail only, like Languages/Experiences (added 2026-12-03).</summary>
    public List<JobSeekerCourseDto>? Courses { get; set; }

    /// <summary>Name of DesiredCategoryId's JobCategory — filled for the office view, the job seeker's own profile and the data-entry worker's profile.</summary>
    public string? DesiredCategoryName { get; set; }
}

/// <summary>Only the "complete profile" fields (BUSINESS_REQUIREMENTS.md §5.1 Step 2–3) —
/// FullName/MobileNumber come from registration and change there, not here.</summary>
public class UpdateJobSeekerProfileDto
{
    [MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string? Email { get; set; }

    [MaxLength(300, ErrorMessage = "العنوان طويل أكتر من اللازم.")]
    public string? Address { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المحافظة طويل أكتر من اللازم.")]
    public string? Governorate { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المدينة طويل أكتر من اللازم.")]
    public string? City { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    [MaxLength(200, ErrorMessage = "المؤهل الدراسي طويل أكتر من اللازم.")]
    public string? Education { get; set; }

    public byte? YearsOfExperience { get; set; }

    [MaxLength(1000, ErrorMessage = "المهارات طويلة أكتر من اللازم.")]
    public string? Skills { get; set; }

    [MaxLength(2000, ErrorMessage = "الملخص المهني طويل أكتر من اللازم.")]
    public string? CareerSummary { get; set; }

    [MaxLength(150, ErrorMessage = "المسمى الوظيفي طويل أكتر من اللازم.")]
    public string? JobTitle { get; set; }

    public Gender? Gender { get; set; }
    public SocialStatus? SocialStatus { get; set; }
    public ConscriptionStatus? ConscriptionStatus { get; set; }
    public ConscriptionServiceRating? ConscriptionServiceRating { get; set; }

    [MaxLength(300, ErrorMessage = "سبب الإعفاء طويل أكتر من اللازم.")]
    public string? ConscriptionExemptionReason { get; set; }

    public bool HasComputerSkills { get; set; }

    [MaxLength(500, ErrorMessage = "تفاصيل مهارات الكمبيوتر طويلة أكتر من اللازم.")]
    public string? ComputerSkillsDetail { get; set; }

    public CareerLevel? CareerLevel { get; set; }
    public DetailedCareerLevel? DetailedCareerLevel { get; set; }

    public EducationLevel? EducationLevel { get; set; }
    public BasicEducationStage? BasicEducationStage { get; set; }
    public IntermediateEducationTrack? IntermediateEducationTrack { get; set; }
    public PostIntermediateType? PostIntermediateType { get; set; }

    [MaxLength(200, ErrorMessage = "تفاصيل المؤهل طويلة أكتر من اللازم.")]
    public string? PostIntermediateDetail { get; set; }

    [MaxLength(200, ErrorMessage = "اسم الكلية طويل أكتر من اللازم.")]
    public string? FacultyName { get; set; }

    [MaxLength(200, ErrorMessage = "التخصص طويل أكتر من اللازم.")]
    public string? Specialization { get; set; }

    [MaxLength(200, ErrorMessage = "اسم الجامعة طويل أكتر من اللازم.")]
    public string? University { get; set; }

    public short? GraduationYear { get; set; }
}

/// <summary>Separate from UpdateJobSeekerProfileDto on purpose — a notification preference, not
/// reviewable profile content, so setting it must never trigger
/// JobSeekerProfileService.RevertApprovalIfNeededAsync.</summary>
public class UpdateDesiredCategoryDto
{
    public Guid? DesiredCategoryId { get; set; }
}

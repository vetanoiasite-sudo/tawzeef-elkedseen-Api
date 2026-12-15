using Tawzeef.Application.Common;
using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Complaints;

/// <summary>BUSINESS_REQUIREMENTS.md §11.2 / API_DOCUMENTATION.md §3.10. Scope note: this slice
/// covers submit -> office triage (validity decision) -> resolve, and a manual decide that fires
/// enforcement for a JobSeeker subject. The automatic 3-strike count/alert
/// (WORKFLOWS_AND_STATE_MACHINES.md §10.3) is deliberately not built yet — deferred until the
/// product owner confirms the open §11.3/§11.4 questions (does an Invalid complaint break the
/// count, is there a time window, etc.).</summary>
public class CreateComplaintDto
{
    [Required(ErrorMessage = "لازم تحدد نوع المشكو منه.")]
    public ComplaintSubjectType SubjectType { get; set; }

    [Required(ErrorMessage = "لازم تحدد المشكو منه.")]
    public Guid SubjectId { get; set; }

    /// <summary>The office where the sender and the subject actually dealt with each other — one of
    /// the options GET api/complaints/subjects returned. Optional for older clients: the first
    /// shared office is used when omitted.</summary>
    public Guid? OfficeId { get; set; }

    [Required(ErrorMessage = "نص الشكوى مطلوب."), MaxLength(2000, ErrorMessage = "نص الشكوى طويل أكتر من اللازم.")]
    public string ComplaintText { get; set; } = string.Empty;
}

/// <summary>Confirmed 2026-12-03 (product owner): the complainant picks the other party from people
/// they actually dealt with — a job seeker sees the companies whose ads they applied to, an employer
/// sees the applicants to their own ads — instead of typing an internal id.</summary>
public class ComplaintSubjectOptionDto
{
    public string SubjectType { get; set; } = string.Empty;
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = string.Empty;
    public Guid OfficeId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    /// <summary>The job titles that connect them — so the complainant recognizes the right one.</summary>
    public List<string> JobTitles { get; set; } = [];
}

public class ComplaintDto
{
    public Guid Id { get; set; }
    public string SenderType { get; set; } = string.Empty;
    /// <summary>Who sent it (job seeker name / company name) — office review views only.</summary>
    public string? SenderName { get; set; }
    public string SubjectType { get; set; } = string.Empty;
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = string.Empty;
    public string ComplaintText { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ValidityDecision { get; set; } = string.Empty;
    public string? ResolutionNotes { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>2026-12-15 (E2E): office detail view only — whether the other party is already
    /// suspended (job seeker) / has cooperation stopped (company) at this office, so the page offers
    /// only the decision that applies. Null on lists and the sender's own view.</summary>
    public bool? SubjectIsBlocked { get; set; }
}

public class ComplaintQueryDto
{
    public ComplaintStatus? Status { get; set; }
    public ComplaintValidityDecision? ValidityDecision { get; set; }
    public ComplaintSubjectType? SubjectType { get; set; }
    /// <summary>2026-12-15 (UX review): the office list's search box — OfficeListSearch.</summary>
    public string? Search { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

/// <summary>Matches API_DOCUMENTATION.md §3.10's example exactly — triage is only ever about the
/// validity call, not the New/UnderReview/WaitingForInformation status itself (that moves
/// implicitly, the same way a JobSeeker profile does on GetById).</summary>
public class TriageComplaintDto
{
    [Required(ErrorMessage = "قرار الفرز مطلوب.")]
    public ComplaintValidityDecision ValidityDecision { get; set; }
}

public class ResolveComplaintDto
{
    /// <summary>Must be Resolved or Rejected — validated in the service, not here, since "any
    /// status" isn't a valid outcome of resolving.</summary>
    [Required(ErrorMessage = "النتيجة مطلوبة.")]
    public ComplaintStatus Outcome { get; set; }

    [Required(ErrorMessage = "ملاحظات الحل مطلوبة."), MaxLength(2000, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string ResolutionNotes { get; set; } = string.Empty;
}

public class DecideEnforcementDto
{
    [Required(ErrorMessage = "نوع القرار مطلوب.")]
    public OfficeDecisionType DecisionType { get; set; }

    [Required(ErrorMessage = "سبب القرار مطلوب."), MaxLength(2000, ErrorMessage = "السبب طويل أكتر من اللازم.")]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>decide changes the *subject* (a JobSeekerProfile or an Employer), not the complaint —
/// Status is whichever of the two status fields the decision touched (ReviewStatus for a
/// JobSeeker, CooperationStatus for an Employer).</summary>
public class DecideResultDto
{
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}

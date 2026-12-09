using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.Interviews;

/// <summary>Everything one applicant's page needs (2026-12-09): where the application stands, the
/// interview, the interview report and the hire follow-up. The job seeker gets the same shape
/// without the report.</summary>
public class ApplicationFlowDto
{
    public Guid ApplicationId { get; set; }
    public Guid JobAdvertisementId { get; set; }
    public string AdTitle { get; set; } = string.Empty;
    public string? EmployerDisplayName { get; set; }
    public string JobSeekerName { get; set; } = string.Empty;
    public DateTime AppliedAt { get; set; }
    public DateTime? WithdrawnAt { get; set; }

    /// <summary>EmployerApplicationOutcome — the step (NotYetContacted = جديد … Hired).</summary>
    public string Stage { get; set; } = string.Empty;
    /// <summary>JobSeekerApplicationStatus — what the seeker sees.</summary>
    public string SeekerStatus { get; set; } = string.Empty;
    public DateTime? LastStatusChangedAt { get; set; }

    /// <summary>Company actions need the ad's payment (2026-12-09).</summary>
    public bool IsAdPaid { get; set; }

    public InterviewDto? Interview { get; set; }
    public InterviewReportDto? Report { get; set; }
    public DateTime? HiredAt { get; set; }
    public HiringFollowUpDto? FollowUp { get; set; }
}

public class SetInterviewDto
{
    [Required(ErrorMessage = "حدد ميعاد المقابلة.")]
    public DateTime? ScheduledAt { get; set; }

    [Required(ErrorMessage = "اكتب مكان المقابلة أو لينكها.")]
    [MaxLength(500, ErrorMessage = "المكان طويل أكتر من اللازم.")]
    public string? LocationOrMeetingDetails { get; set; }
}

public class RejectApplicantDto
{
    /// <summary>"NotSuitable" | "NoResponse" | "ApplicantDeclined"</summary>
    [Required(ErrorMessage = "اختار سبب الرفض.")]
    public string Reason { get; set; } = string.Empty;

    [MaxLength(1000, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }
}

public class InterviewResultDto
{
    public bool Attended { get; set; }

    /// <summary>When attended: true = accepted (hired), false = rejected.</summary>
    public bool? Accepted { get; set; }

    /// <summary>Accepted only: the first working day.</summary>
    public DateTime? StartDate { get; set; }

    // Optional short report (2026-12-09: the report is optional).
    [MaxLength(2000, ErrorMessage = "النص طويل أكتر من اللازم.")]
    public string? Strengths { get; set; }

    [MaxLength(2000, ErrorMessage = "النص طويل أكتر من اللازم.")]
    public string? Concerns { get; set; }

    [MaxLength(2000, ErrorMessage = "النص طويل أكتر من اللازم.")]
    public string? Notes { get; set; }
}

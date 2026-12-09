namespace Tawzeef.Domain.Enums;

/// <summary>WORKFLOWS_AND_STATE_MACHINES.md §7 — Employer-facing track of JobApplication. Since
/// 2026-12-09 (product owner: "حسّن الفلو بتاع القبول والرفض") it is the applicant's step in one
/// clear flow, driven by ApplicationFlowService: new → interview scheduled (or rejected) →
/// after the interview: hired / rejected / didn't attend. 0–3 keep their stored values.</summary>
public enum EmployerApplicationOutcome : byte
{
    /// <summary>جديد — nothing decided yet.</summary>
    NotYetContacted = 0,
    /// <summary>مقابلة محددة — an active Scheduled interview exists.</summary>
    ContactedInterviewScheduled = 1,
    /// <summary>مرفوض (مش مناسب) — rejected before an interview.</summary>
    ContactedRefused = 2,
    /// <summary>مرفوض — مردّش على التواصل.</summary>
    NoResponseAfterContact = 3,
    /// <summary>اتعيّن — accepted after the interview; HiredAt + follow-up report set.</summary>
    Hired = 4,
    /// <summary>مرفوض بعد المقابلة.</summary>
    RejectedAfterInterview = 5,
    /// <summary>محضرش المقابلة.</summary>
    DidNotAttendInterview = 6,
    /// <summary>المتقدم اعتذر عن الوظيفة.</summary>
    ApplicantDeclined = 7,
}

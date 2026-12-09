namespace Tawzeef.Domain.Enums;

/// <summary>WORKFLOWS_AND_STATE_MACHINES.md §7 — Job-seeker-facing track, recomputed from
/// EmployerApplicationOutcome by the service, never written directly by the Job Seeker.
/// 2026-12-09: Hired added; every rejection shows as ContactedNotSuitable ("متقبلتش المرة دي").</summary>
public enum JobSeekerApplicationStatus : byte
{
    NotContacted = 0,
    ContactedNotSuitable = 1,
    ContactedInterviewScheduled = 2,
    Hired = 3,
}

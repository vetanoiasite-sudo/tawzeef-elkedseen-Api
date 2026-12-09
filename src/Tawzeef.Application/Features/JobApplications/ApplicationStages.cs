using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobApplications;

/// <summary>The one place an application's step changes (2026-12-09): both status columns move
/// together and the change is written to ApplicationStatusHistory. Used by ApplicationFlowService
/// (the company's step-by-step actions), the legacy outcome endpoint and the office's own hire.</summary>
public static class ApplicationStages
{
    /// <summary>WORKFLOWS §7's mapping, extended 2026-12-09: every kind of "no" shows the seeker
    /// the same gentle "متقبلتش المرة دي"; a hire shows as Hired.</summary>
    public static JobSeekerApplicationStatus SeekerFacing(EmployerApplicationOutcome outcome) => outcome switch
    {
        EmployerApplicationOutcome.NotYetContacted => JobSeekerApplicationStatus.NotContacted,
        EmployerApplicationOutcome.ContactedInterviewScheduled => JobSeekerApplicationStatus.ContactedInterviewScheduled,
        EmployerApplicationOutcome.Hired => JobSeekerApplicationStatus.Hired,
        EmployerApplicationOutcome.ContactedRefused
            or EmployerApplicationOutcome.NoResponseAfterContact
            or EmployerApplicationOutcome.RejectedAfterInterview
            or EmployerApplicationOutcome.DidNotAttendInterview
            or EmployerApplicationOutcome.ApplicantDeclined => JobSeekerApplicationStatus.ContactedNotSuitable,
        _ => JobSeekerApplicationStatus.NotContacted,
    };

    public static string SeekerLabel(JobSeekerApplicationStatus status) => status switch
    {
        JobSeekerApplicationStatus.NotContacted => "لسه بيتراجع",
        JobSeekerApplicationStatus.ContactedNotSuitable => "متقبلتش المرة دي",
        JobSeekerApplicationStatus.ContactedInterviewScheduled => "عندك مقابلة",
        JobSeekerApplicationStatus.Hired => "اتقبلت",
        _ => status.ToString(),
    };

    public static bool IsRejection(EmployerApplicationOutcome outcome) => outcome is
        EmployerApplicationOutcome.ContactedRefused or EmployerApplicationOutcome.NoResponseAfterContact
        or EmployerApplicationOutcome.RejectedAfterInterview or EmployerApplicationOutcome.DidNotAttendInterview
        or EmployerApplicationOutcome.ApplicantDeclined;

    /// <summary>Moves the application to <paramref name="outcome"/> and records it; returns whether
    /// the seeker-facing status changed (callers notify the seeker in their own words).</summary>
    public static async Task<bool> SetAsync(
        IUnitOfWork uow, JobApplication application, EmployerApplicationOutcome outcome,
        Guid changedBy, ApplicationActorRole actor, string? notes = null, CancellationToken ct = default)
    {
        var oldEmployer = application.EmployerFacingStatus;
        var oldSeeker = application.JobSeekerFacingStatus;
        var newSeeker = SeekerFacing(outcome);

        application.EmployerFacingStatus = outcome;
        application.JobSeekerFacingStatus = newSeeker;
        application.LastStatusChangedAt = DateTime.UtcNow;
        uow.Repository<JobApplication>().Update(application);

        if (oldEmployer != outcome)
            await uow.Repository<ApplicationStatusHistory>().AddAsync(new ApplicationStatusHistory
            {
                Id = Guid.NewGuid(),
                JobApplicationId = application.Id,
                StatusDomain = ApplicationStatusDomain.EmployerFacing,
                OldStatus = (byte)oldEmployer,
                NewStatus = (byte)outcome,
                ChangedBy = changedBy,
                ActorRole = actor,
                Notes = notes,
            }, ct);
        if (oldSeeker != newSeeker)
            await uow.Repository<ApplicationStatusHistory>().AddAsync(new ApplicationStatusHistory
            {
                Id = Guid.NewGuid(),
                JobApplicationId = application.Id,
                StatusDomain = ApplicationStatusDomain.JobSeekerFacing,
                OldStatus = (byte)oldSeeker,
                NewStatus = (byte)newSeeker,
                ChangedBy = changedBy,
                ActorRole = actor,
                Notes = notes,
            }, ct);
        return oldSeeker != newSeeker;
    }
}

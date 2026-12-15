using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Complaints;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Complaints;

public class ComplaintReviewService(
    IUnitOfWork uow,
    IJobSeekerReviewService jobSeekerReviewService,
    IEmployerReviewService employerReviewService,
    INotificationService notificationService) : IComplaintReviewService
{
    private const int ComplaintThreshold = 3;

    public async Task<ServiceResult<PagedResult<ComplaintDto>>> ListQueueAsync(
        Guid officeId, ComplaintQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        // Search: the complaint's text, who sent it, or who it's about.
        var search = OfficeListSearch.Clean(query.Search);
        var searchUserIds = new List<Guid>();
        var searchSubjectIds = new List<Guid>();
        if (search != null)
        {
            searchUserIds = await OfficeListSearch.MatchingUserIdsAsync(uow, search, ct);
            searchSubjectIds.AddRange((await uow.Repository<JobSeekerProfile>().ListAsync(
                p => p.FullName.Contains(search) || searchUserIds.Contains(p.UserId), ct: ct)).Select(p => p.Id));
            searchSubjectIds.AddRange((await uow.Repository<Employer>().ListAsync(
                e => e.DisplayName.Contains(search) || e.LegalName.Contains(search) || searchUserIds.Contains(e.UserId), ct: ct)).Select(e => e.Id));
        }

        var page = await uow.Repository<Complaint>().PageAsync(
            pageIndex,
            pageSize,
            c => c.OfficeId == officeId
                && (search == null
                    || c.ComplaintText.Contains(search)
                    || searchUserIds.Contains(c.SubmittedByUserId)
                    || searchSubjectIds.Contains(c.SubjectId))
                && (!query.Status.HasValue || c.Status == query.Status.Value)
                && (!query.ValidityDecision.HasValue || c.ValidityDecision == query.ValidityDecision.Value)
                && (!query.SubjectType.HasValue || c.SubjectType == query.SubjectType.Value),
            orderBy: c => c.CreationDate,
            descending: true,
            ct: ct);

        var names = await ComplaintSubjectResolver.ResolveNamesAsync(uow, page.Items, ct);
        var senderNames = await SenderNameResolver.ResolveAsync(uow, page.Items.Select(c => c.SubmittedByUserId), ct);

        return ServiceResult<PagedResult<ComplaintDto>>.Success(new PagedResult<ComplaintDto>
        {
            Items = page.Items.Select(c => c.ToDto(
                names.GetValueOrDefault(c.SubjectId, string.Empty), senderNames.GetValueOrDefault(c.SubmittedByUserId))).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult<ComplaintDto>> GetByIdAsync(Guid officeId, Guid id, CancellationToken ct = default, bool startReview = true)
    {
        var complaint = await uow.Repository<Complaint>().FindAsync(c => c.Id == id && c.OfficeId == officeId, ct: ct);
        if (complaint is null) return ServiceResult<ComplaintDto>.NotFound("الشكوى دي مش موجودة.");

        // Same implicit-transition convention as the job seeker review queue: opening a New
        // complaint is "Office opens it" (WORKFLOWS_AND_STATE_MACHINES.md §10.1) — no separate
        // endpoint for it.
        if (startReview && complaint.Status == ComplaintStatus.New)
        {
            complaint.Status = ComplaintStatus.UnderReview;
            uow.Repository<Complaint>().Update(complaint);
            await uow.SaveChangesAsync(ct);
        }

        return ServiceResult<ComplaintDto>.Success(await OfficeDtoAsync(complaint, officeId, ct));
    }

    public async Task<ServiceResult<ComplaintDto>> TriageAsync(
        Guid officeId, Guid reviewerId, Guid id, ComplaintValidityDecision validityDecision, CancellationToken ct = default)
    {
        if (validityDecision == ComplaintValidityDecision.Pending)
            return ServiceResult<ComplaintDto>.Invalid("قرار الفرز لازم يكون يا صحيحة يا مش صحيحة.");

        var complaint = await uow.Repository<Complaint>().FindAsync(c => c.Id == id && c.OfficeId == officeId, ct: ct);
        if (complaint is null) return ServiceResult<ComplaintDto>.NotFound("الشكوى دي مش موجودة.");

        if (complaint.Status is not (ComplaintStatus.UnderReview or ComplaintStatus.WaitingForInformation))
            return ServiceResult<ComplaintDto>.Conflict("الفرز بيكون بس للشكوى اللي لسه تحت المراجعة.");

        var wasAlreadyValid = complaint.ValidityDecision == ComplaintValidityDecision.Valid;
        complaint.ValidityDecision = validityDecision;
        complaint.ReviewedBy = reviewerId;
        complaint.ReviewedAt = DateTime.UtcNow;
        uow.Repository<Complaint>().Update(complaint);

        // WORKFLOWS_AND_STATE_MACHINES.md §10.3: hitting the threshold only ever raises an
        // alert/task for the office — never an automatic suspension. Fired exactly once, the
        // triage that makes the count *reach* 3 (not every triage past it), so OfficeAdmins get one
        // notification per subject, not one per complaint.
        // Re-marking an already-Valid complaint must not fire the threshold alert again (2026-12-03).
        if (validityDecision == ComplaintValidityDecision.Valid && !wasAlreadyValid)
        {
            // Counts against the database, which doesn't see this complaint's own pending change
            // yet (SaveChangesAsync hasn't run) — exclude it by id and add 1 for it explicitly,
            // rather than counting first and saving second, which would need a second commit.
            var otherValidCount = await uow.Repository<Complaint>().CountAsync(
                c => c.Id != complaint.Id && c.SubjectType == complaint.SubjectType && c.SubjectId == complaint.SubjectId && c.ValidityDecision == ComplaintValidityDecision.Valid, ct);
            if (otherValidCount + 1 == ComplaintThreshold)
            {
                var subjectNameForAlert = await ComplaintSubjectResolver.ResolveOneNameAsync(uow, complaint.SubjectType, complaint.SubjectId, ct);
                await notificationService.CreateForOfficeAdminsAsync(
                    officeId, "Complaint.ThresholdReached",
                    $"الشكاوى الصحيحة ضد \"{subjectNameForAlert}\" وصلت 3 — محتاج قرار من إدارة المكتب.",
                    complaint.SubjectType.ToString(), complaint.SubjectId, ct);
            }
        }

        await uow.SaveChangesAsync(ct);

        return ServiceResult<ComplaintDto>.Success(await OfficeDtoAsync(complaint, officeId, ct));
    }

    public async Task<ServiceResult<ComplaintDto>> ResolveAsync(
        Guid officeId, Guid reviewerId, Guid id, ComplaintStatus outcome, string resolutionNotes, CancellationToken ct = default)
    {
        if (outcome is not (ComplaintStatus.Resolved or ComplaintStatus.Rejected))
            return ServiceResult<ComplaintDto>.Invalid("النتيجة لازم تكون يا اتحلّت يا اترفضت.");

        var complaint = await uow.Repository<Complaint>().FindAsync(c => c.Id == id && c.OfficeId == officeId, ct: ct);
        if (complaint is null) return ServiceResult<ComplaintDto>.NotFound("الشكوى دي مش موجودة.");

        if (complaint.Status is not (ComplaintStatus.UnderReview or ComplaintStatus.WaitingForInformation))
            return ServiceResult<ComplaintDto>.Conflict("الحل بيكون بس للشكوى اللي لسه تحت المراجعة.");
        // Confirmed 2026-12-03: closing a complaint before deciding Valid/Invalid locked it out of
        // triage forever, so a real complaint could never count toward the 3-complaint threshold.
        if (complaint.ValidityDecision == ComplaintValidityDecision.Pending)
            return ServiceResult<ComplaintDto>.Conflict("حدّد الأول الشكوى صحيحة ولا لأ قبل ما تقفلها.");

        complaint.Status = outcome;
        complaint.ResolutionNotes = resolutionNotes.Trim();
        complaint.ReviewedBy = reviewerId;
        complaint.ReviewedAt = DateTime.UtcNow;
        uow.Repository<Complaint>().Update(complaint);

        // Confirmed 2026-12-02 (real complaint): this used to say only "تمت المراجعة" with no
        // indication of what the office actually decided — the complainant had to click through
        // to find out. ResolutionNotes is exactly the office's own explanation for them.
        await notificationService.CreateAsync(
            officeId, complaint.SubmittedByUserId,
            outcome == ComplaintStatus.Resolved ? "Complaint.Resolved" : "Complaint.Rejected",
            outcome == ComplaintStatus.Resolved
                ? $"شكوتك اتراجعت واتاخد فيها الإجراء اللازم: {complaint.ResolutionNotes}"
                : $"شكوتك اتراجعت وطلعت مش صحيحة: {complaint.ResolutionNotes}",
            nameof(Complaint), complaint.Id, ct);

        await uow.SaveChangesAsync(ct);

        return ServiceResult<ComplaintDto>.Success(await OfficeDtoAsync(complaint, officeId, ct));
    }

    /// <summary>The office's view of one complaint: names plus (2026-12-15, E2E) whether the other
    /// party is already suspended / has cooperation stopped here, so the page offers only the
    /// decision that applies instead of both buttons at once.</summary>
    private async Task<ComplaintDto> OfficeDtoAsync(Complaint complaint, Guid officeId, CancellationToken ct)
    {
        var subjectName = await ComplaintSubjectResolver.ResolveOneNameAsync(uow, complaint.SubjectType, complaint.SubjectId, ct);
        var dto = complaint.ToDto(subjectName, await SenderNameOfAsync(complaint, ct));
        dto.SubjectIsBlocked = complaint.SubjectType == ComplaintSubjectType.Employer
            ? (await uow.Repository<EmployerOfficeApplication>().FindAsync(
                a => a.EmployerId == complaint.SubjectId && a.OfficeId == officeId, ct: ct))?.CooperationStatus == EmployerCooperationStatus.Stopped
            : (await uow.Repository<JobSeekerOfficeApplication>().FindAsync(
                a => a.JobSeekerId == complaint.SubjectId && a.OfficeId == officeId, ct: ct))?.ReviewStatus == JobSeekerReviewStatus.Suspended;
        return dto;
    }

    private async Task<string?> SenderNameOfAsync(Complaint complaint, CancellationToken ct) =>
        (await SenderNameResolver.ResolveAsync(uow, [complaint.SubmittedByUserId], ct)).GetValueOrDefault(complaint.SubmittedByUserId);

    public async Task<ServiceResult<DecideResultDto>> DecideAsync(
        Guid officeId, Guid reviewerId, Guid id, OfficeDecisionType decisionType, string reason, CancellationToken ct = default)
    {
        var complaint = await uow.Repository<Complaint>().FindAsync(c => c.Id == id && c.OfficeId == officeId, ct: ct);
        if (complaint is null) return ServiceResult<DecideResultDto>.NotFound("الشكوى دي مش موجودة.");

        // BUSINESS_REQUIREMENTS.md §11.5 step 3/RBAC_PERMISSIONS.md §0 item 5: only a
        // confirmed-valid complaint may lead to an enforcement decision.
        if (complaint.ValidityDecision != ComplaintValidityDecision.Valid)
            return ServiceResult<DecideResultDto>.Invalid("القرار التأديبي بيتاخد بس لو اتأكد إن الشكوى صحيحة.");

        // Reuses JobSeekerReviewService.Suspend/ReinstateAsync and EmployerReviewService.Stop/
        // ResumeCooperationAsync exactly — those are where the real status transition happens and
        // the OfficeDecision audit row is written (API_DOCUMENTATION.md §3.10/§3.5: "the only
        // endpoint that may change ..." is read here as "the only code path", not literally one
        // URL — the direct /office/job-seekers|employers/{id}/... routes and this one both funnel
        // through it).
        if (complaint.SubjectType == ComplaintSubjectType.JobSeeker)
        {
            var result = decisionType switch
            {
                OfficeDecisionType.Suspend => await jobSeekerReviewService.SuspendAsync(officeId, reviewerId, complaint.SubjectId, reason, ct),
                OfficeDecisionType.Reinstate => await jobSeekerReviewService.ReinstateAsync(officeId, reviewerId, complaint.SubjectId, reason, ct),
                _ => ServiceResult<JobSeekerProfileDto>.Invalid("نوع القرار ده مبينطبقش على باحث عن عمل."),
            };
            if (!result.IsSuccess) return PropagateError<JobSeekerProfileDto>(result);
            return ServiceResult<DecideResultDto>.Success(new DecideResultDto
            {
                SubjectId = result.Data!.Id,
                SubjectName = result.Data.FullName,
                Status = result.Data.OfficeApplication?.ReviewStatus ?? string.Empty,
            });
        }
        else
        {
            var result = decisionType switch
            {
                OfficeDecisionType.StopCooperation => await employerReviewService.StopCooperationAsync(officeId, reviewerId, complaint.SubjectId, reason, ct),
                OfficeDecisionType.ResumeCooperation => await employerReviewService.ResumeCooperationAsync(officeId, reviewerId, complaint.SubjectId, reason, ct),
                _ => ServiceResult<EmployerProfileDto>.Invalid("نوع القرار ده مبينطبقش على صاحب عمل."),
            };
            if (!result.IsSuccess) return PropagateError<EmployerProfileDto>(result);
            return ServiceResult<DecideResultDto>.Success(new DecideResultDto
            {
                SubjectId = result.Data!.Id,
                SubjectName = result.Data.DisplayName,
                Status = result.Data.OfficeApplication?.CooperationStatus ?? string.Empty,
            });
        }
    }

    /// <summary>ServiceResult.Fail is protected, so a failed ServiceResult&lt;TSource&gt; can't be
    /// reshaped into a ServiceResult&lt;DecideResultDto&gt; directly — re-derive it from the public
    /// factory that matches the source's Error category instead.</summary>
    private static ServiceResult<DecideResultDto> PropagateError<TSource>(ServiceResult<TSource> source) => source.Error switch
    {
        ResultError.NotFound => ServiceResult<DecideResultDto>.NotFound(source.ErrorMessages.ToArray()),
        ResultError.Conflict => ServiceResult<DecideResultDto>.Conflict(source.ErrorMessages.ToArray()),
        ResultError.Forbidden => ServiceResult<DecideResultDto>.Forbidden(source.ErrorMessages.ToArray()),
        _ => ServiceResult<DecideResultDto>.Invalid(source.ErrorMessages.ToArray()),
    };
}

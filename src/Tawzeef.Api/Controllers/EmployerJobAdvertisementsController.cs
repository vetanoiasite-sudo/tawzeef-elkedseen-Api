using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.CvTopUps;
using Tawzeef.Application.Features.EmployerStaff;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>Employer self-service — API_DOCUMENTATION.md §3.6/§3.8's /api/employer/job-advertisements routes.</summary>
[Route("api/employer/job-advertisements")]
public class EmployerJobAdvertisementsController(
    IJobAdvertisementService service, IApplicantReviewService applicantReviewService, IEmployerStaffService staff, ICvTopUpService cvTopUps,
    ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] JobAdvertisementQueryDto query, CancellationToken ct)
        => RespondPaged(await service.ListMineAsync(RequireUserId(), query, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        => Respond(await service.GetMineByIdAsync(RequireUserId(), id, ct));

    /// <summary>What the create/edit-ad form's package picker shows — active packages for the
    /// office the employer is currently choosing.</summary>
    [HttpGet("packages")]
    public async Task<IActionResult> ListPackages([FromQuery] Guid officeId, CancellationToken ct)
        => Respond(await service.ListActivePackagesForOfficeAsync(officeId, ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateJobAdvertisementDto dto, CancellationToken ct)
        => await Logged(await service.CreateAsync(RequireUserId(), dto, ct), "أنشأ إعلان", ct);

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateJobAdvertisementDto dto, CancellationToken ct)
        => await Logged(await service.UpdateAsync(RequireUserId(), id, dto, ct), "عدّل إعلان", ct);

    [HttpPost("{id:guid}/submit")]
    [RequiresPermission("jobadvertisements.submit")]
    public async Task<IActionResult> SubmitForReview(Guid id, CancellationToken ct)
        => await Logged(await service.SubmitForReviewAsync(RequireUserId(), id, ct), "أرسل للمراجعة إعلان", ct);

    [HttpPost("{id:guid}/close")]
    [RequiresPermission("jobadvertisements.close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct)
        => await Logged(await service.CloseAsync(RequireUserId(), id, ct), "قفل إعلان", ct);

    [HttpPost("{id:guid}/renew")]
    [RequiresPermission("jobadvertisements.renew")]
    public async Task<IActionResult> Renew(Guid id, CancellationToken ct)
        => await Logged(await service.RenewAsync(RequireUserId(), id, ct), "جدّد إعلان", ct);

    [HttpGet("{id:guid}/applicants")]
    [RequiresPermission("jobapplications.view")]
    public async Task<IActionResult> ListApplicants(Guid id, [FromQuery] JobApplicationQueryDto query, CancellationToken ct)
        => RespondPaged(await applicantReviewService.ListForEmployerAsync(RequireUserId(), id, query, ct));

    /// <summary>2026-12-09: see more CVs — what's possible now, the waiting request and history.</summary>
    [HttpGet("{id:guid}/cv-topups")]
    public async Task<IActionResult> GetCvTopUps(Guid id, CancellationToken ct)
        => Respond(await cvTopUps.GetForEmployerAsync(RequireUserId(), id, ct));

    [HttpPost("{id:guid}/cv-topups")]
    // Same permission as creating an ad: the owner and the company's staff (2026-12-09).
    [RequiresPermission("jobadvertisements.create")]
    public async Task<IActionResult> RequestCvTopUp(Guid id, [FromBody] RequestCvTopUpDto dto, CancellationToken ct)
        => Respond(await cvTopUps.RequestAsync(RequireUserId(), id, dto, ct));

    [HttpPost("cv-topups/{topUpId:guid}/cancel")]
    [RequiresPermission("jobadvertisements.create")]
    public async Task<IActionResult> CancelCvTopUp(Guid topUpId, CancellationToken ct)
        => Respond(await cvTopUps.CancelAsync(RequireUserId(), topUpId, ct));

    /// <summary>Records "who did what" for the company (2026-12-08) after a successful change.</summary>
    private async Task<IActionResult> Logged(ServiceResult<JobAdvertisementDto> result, string verb, CancellationToken ct)
    {
        if (result.IsSuccess) await staff.LogAdAsync(RequireUserId(), result.Data!.Id, result.Data.Title, verb, ct);
        return Respond(result);
    }

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
}

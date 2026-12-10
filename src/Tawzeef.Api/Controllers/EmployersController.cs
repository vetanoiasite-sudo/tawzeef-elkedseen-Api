using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.EmployerStaff;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>Self-service, mirrors JobSeekersController exactly — RBAC_PERMISSIONS.md's
/// employers.*own verbs, not the office review surface (OfficeEmployersController).</summary>
[Route("api/employers")]
public class EmployersController(
    IEmployerProfileService service,
    IEmployerFollowUpService followUpService,
    IEmployerStaffService staffService,
    ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("me")]
    [RequiresPermission("employers.viewown")]
    public async Task<IActionResult> GetMyProfile(CancellationToken ct)
        => Respond(await service.GetMyProfileAsync(RequireUserId(), ct));

    [HttpPut("me")]
    [RequiresPermission("employers.editown")]
    public async Task<IActionResult> UpdateMyProfile([FromBody] UpdateEmployerProfileDto dto, CancellationToken ct)
        => Respond(await service.UpdateMyProfileAsync(RequireUserId(), dto, ct));

    /// <summary>The company's status at the office — owner and (2026-12-08) company staff, who need
    /// it to post ads; it carries no sensitive company data. El-Kedseen (2026-12-10): one office
    /// only, so a single row and no "apply to another office" anymore.</summary>
    [HttpGet("me/offices")]
    [RequiresPermission("employers.viewoffices")]
    public async Task<IActionResult> GetMyOffices(CancellationToken ct)
        => Respond(await service.GetMyOfficeApplicationsAsync(RequireUserId(), ct));

    [HttpPost("me/documents")]
    [RequiresPermission("employers.uploaddocuments")]
    public async Task<IActionResult> UploadDocument([FromForm] UploadEmployerDocumentRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = request.File.OpenReadStream();
        return Respond(await service.UploadDocumentAsync(
            RequireUserId(), request.DocumentType, stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }

    [HttpPost("me/submit")]
    [RequiresPermission("employers.submit")]
    public async Task<IActionResult> SubmitForReview(CancellationToken ct)
        => Respond(await service.SubmitForReviewAsync(RequireUserId(), ct));

    /// <summary>Lets the employer view/download their own already-uploaded document — the upload
    /// response never carries the file itself back.</summary>
    [HttpGet("me/documents/{id:guid}")]
    [RequiresPermission("employers.viewown")]
    public async Task<IActionResult> GetDocument(Guid id, CancellationToken ct)
    {
        var result = await service.GetDocumentFileAsync(RequireUserId(), id, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>No review workflow — a logo upload just replaces the previous one. Reuses
    /// employers.editown, same as every other self-service profile edit.</summary>
    [HttpPost("me/logo")]
    [RequiresPermission("employers.editown")]
    public async Task<IActionResult> UploadLogo(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = file.OpenReadStream();
        return Respond(await service.UploadLogoAsync(RequireUserId(), stream, file.FileName, file.ContentType, file.Length, ct));
    }

    /// <summary>The one file this app serves to an anonymous caller — a company logo is meant for
    /// public job listings, not sensitive like every other upload here (EmployerLogoStorageKey's
    /// doc comment on the Employer entity).</summary>
    [HttpGet("{id:guid}/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> GetLogo(Guid id, CancellationToken ct)
    {
        var logo = await service.GetLogoFileAsync(id, ct);
        if (logo is null) return NotFound();

        return File(logo.Content, logo.ContentType);
    }

    /// <summary>The home page's "cooperating companies" showcase, and its "view all" page
    /// (2026-11-25) — public, no auth, Approved + Active cooperation with at least one office
    /// only.</summary>
    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetCooperatingEmployers([FromQuery] PublicEmployerQueryDto query, CancellationToken ct)
        => RespondPaged(await service.SearchCooperatingAsync(query, ct));

    /// <summary>The public "view this company's profile" page (2026-11-25) — public, no auth.
    /// Same anonymity rule as a paused job ad: a non-cooperating employer's id confirms
    /// nothing.</summary>
    [HttpGet("{id:guid}/public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicEmployer(Guid id, CancellationToken ct)
        => Respond(await service.GetPublicCooperatingByIdAsync(id, ct));

    /// <summary>The employer's own reply to "are you satisfied with this hire?" — {id} is the
    /// Notification row's RelatedId, naming the HiringFollowUpReport it answers.</summary>
    [HttpPost("me/follow-up/hiring-follow-up/{id:guid}/respond")]
    [RequiresPermission("hiringfollowupreports.respondemployer")]
    public async Task<IActionResult> RespondToHiringFollowUp(Guid id, [FromBody] RespondEmployerHiringFollowUpDto dto, CancellationToken ct)
    {
        var result = await followUpService.RespondToHiringFollowUpAsync(RequireUserId(), id, dto, ct);
        if (result.IsSuccess) await staffService.LogHiringFollowUpAsync(RequireUserId(), id, ct);
        return Respond(result);
    }

    /// <summary>Company name + logo — all a company staff member sees of the company (2026-12-08).</summary>
    [HttpGet("me/card")]
    [RequiresPermission("employers.viewoffices")]
    public async Task<IActionResult> GetMyCard(CancellationToken ct)
        => Respond(await staffService.GetCardAsync(RequireUserId(), ct));

    // ---- Company staff (owner only, 2026-12-08) ----

    [HttpGet("me/staff")]
    [RequiresPermission("employers.managestaff")]
    public async Task<IActionResult> ListStaff(CancellationToken ct)
        => Respond(await staffService.ListAsync(RequireUserId(), ct));

    [HttpPost("me/staff")]
    [RequiresPermission("employers.managestaff")]
    public async Task<IActionResult> InviteStaff([FromBody] InviteEmployerStaffDto dto, CancellationToken ct)
        => Respond(await staffService.InviteAsync(RequireUserId(), dto, RequestOrigin(), ct));

    /// <summary>Stops a member (closes their account) or withdraws a pending invite.</summary>
    [HttpDelete("me/staff/{id:guid}")]
    [RequiresPermission("employers.managestaff")]
    public async Task<IActionResult> RemoveStaff(Guid id, CancellationToken ct)
        => Respond(await staffService.RemoveAsync(RequireUserId(), id, ct));

    [HttpGet("me/activity")]
    [RequiresPermission("employers.managestaff")]
    public async Task<IActionResult> Activity([FromQuery] int take, CancellationToken ct)
        => Respond(await staffService.ActivityAsync(RequireUserId(), take, ct));

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();

    /// <summary>Same as OfficeUsersController.RequestOrigin — the invite link's site when
    /// App:FrontendBaseUrl isn't configured.</summary>
    private string RequestOrigin()
    {
        var origin = Request.Headers.Origin.ToString();
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            return uri.GetLeftPart(UriPartial.Authority);
        return $"{Request.Scheme}://{Request.Host}";
    }
}

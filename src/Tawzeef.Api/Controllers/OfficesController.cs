using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.Offices;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>El-Kedseen (2026-12-10): one office only — no creating, turning off, counting or
/// exporting offices, and no public office page. The SuperAdmin edits the office's data and logo.</summary>
[Route("api/[controller]")]
public class OfficesController(IOfficeService service, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    [SuperAdminOnly]
    public async Task<IActionResult> GetOffices(CancellationToken ct)
        => Respond(await service.ListAsync(ct));

    [HttpPut("{id:guid}")]
    [SuperAdminOnly]
    public async Task<IActionResult> UpdateOffice(Guid id, [FromBody] UpdateOfficeDto dto, CancellationToken ct)
        => Respond(await service.UpdateAsync(id, dto, ct));

    /// <summary>Name/city/logo only. El-Kedseen (2026-12-10): no office picker anymore — this is the
    /// one office, used by the header for its logo.</summary>
    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicOffices(CancellationToken ct)
        => Respond(await service.ListPublicAsync(ct));

    /// <summary>El-Kedseen, 2026-12-10: the office's working hours and whether it's open now — public,
    /// every page that sends something for review warns when it isn't (OfficeWorkingHours).</summary>
    [HttpGet("working-hours")]
    [AllowAnonymous]
    public async Task<IActionResult> GetWorkingHours(CancellationToken ct)
        => Respond(await service.GetWorkingHoursAsync(ct));

    /// <summary>Only the service manager (مدير الخدمة) — checked in OfficeService.</summary>
    [HttpPut("me/working-hours")]
    [RequiresPermission("offices.edit")]
    public async Task<IActionResult> UpdateMyWorkingHours([FromBody] UpdateOfficeWorkingHoursDto dto, CancellationToken ct)
        => Respond(await service.SetWorkingHoursAsync(RequireOfficeId(), currentUser.Id ?? throw new UnauthorizedAccessException(), dto, ct));

    /// <summary>The office's own self-service "my office" profile page (2026-11-25) — mirrors
    /// JobSeekersController/EmployersController's "me" pattern. OfficeAdmin gets every permission
    /// for their own office automatically (PermissionChecker); OfficeStaff needs an explicit
    /// offices.view/offices.edit StaffPermissionGrant, same as any other staff-grantable action.</summary>
    [HttpGet("me")]
    [RequiresPermission("offices.view")]
    public async Task<IActionResult> GetMyOffice(CancellationToken ct)
        => Respond(await service.GetByIdAsync(RequireOfficeId(), ct));

    [HttpPut("me")]
    [RequiresPermission("offices.edit")]
    public async Task<IActionResult> UpdateMyOffice([FromBody] UpdateOfficeDto dto, CancellationToken ct)
        => Respond(await service.UpdateAsync(RequireOfficeId(), dto, ct));

    [HttpPost("me/logo")]
    [RequiresPermission("offices.edit")]
    public async Task<IActionResult> UploadMyLogo(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = file.OpenReadStream();
        return Respond(await service.UploadLogoAsync(RequireOfficeId(), stream, file.FileName, file.ContentType, file.Length, ct));
    }

    /// <summary>No review workflow — a logo upload just replaces the previous one. Reuses
    /// offices.edit, same as every other SuperAdmin office edit.</summary>
    [HttpPost("{id:guid}/logo")]
    [SuperAdminOnly]
    [RequiresPermission("offices.edit")]
    public async Task<IActionResult> UploadLogo(Guid id, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = file.OpenReadStream();
        return Respond(await service.UploadLogoAsync(id, stream, file.FileName, file.ContentType, file.Length, ct));
    }

    /// <summary>The one file this app serves to an anonymous caller for an office — a logo is
    /// meant for public display, not sensitive like everything else (EmploymentOffice.LogoStorageKey's
    /// doc comment).</summary>
    [HttpGet("{id:guid}/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> GetLogo(Guid id, CancellationToken ct)
    {
        var logo = await service.GetLogoFileAsync(id, ct);
        if (logo is null) return NotFound();

        return File(logo.Content, logo.ContentType);
    }

    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();
}

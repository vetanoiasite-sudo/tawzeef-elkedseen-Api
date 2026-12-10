using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.Advertisers;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>Advertiser self-service — mirrors EmployersController's "me" section. Every action is
/// gated on commercialads.view/editown (this account type has no dedicated permission module of
/// its own — peppy-greeting-lighthouse.md's plan only asked for ad/package management).</summary>
[Route("api/advertiser")]
public class AdvertisersController(IAdvertiserProfileService service, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("me")]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> GetMyProfile(CancellationToken ct)
        => Respond(await service.GetMyProfileAsync(RequireUserId(), ct));

    [HttpPut("me")]
    [RequiresPermission("commercialads.editown")]
    public async Task<IActionResult> UpdateMyProfile([FromBody] UpdateAdvertiserProfileDto dto, CancellationToken ct)
        => Respond(await service.UpdateMyProfileAsync(RequireUserId(), dto, ct));

    /// <summary>El-Kedseen (2026-12-10): one office only — a single row, no "add an office".</summary>
    [HttpGet("me/offices")]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> GetMyOffices(CancellationToken ct)
        => Respond(await service.GetMyOfficeApplicationsAsync(RequireUserId(), ct));

    [HttpPost("me/logo")]
    [RequiresPermission("commercialads.editown")]
    public async Task<IActionResult> UploadLogo(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = file.OpenReadStream();
        return Respond(await service.UploadLogoAsync(RequireUserId(), stream, file.FileName, file.ContentType, file.Length, ct));
    }

    /// <summary>Public, no auth — same reasoning as Employer's own logo endpoint.</summary>
    [HttpGet("{id:guid}/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> GetLogo(Guid id, CancellationToken ct)
    {
        var logo = await service.GetLogoFileAsync(id, ct);
        if (logo is null) return NotFound();

        return File(logo.Content, logo.ContentType);
    }

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
}

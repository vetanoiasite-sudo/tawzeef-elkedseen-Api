using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.CvReading;

namespace Tawzeef.Api.Controllers;

/// <summary>Reads a CV into text + the sure fields (confirmed 2026-12-16) — see CvReadingService.
/// Two doors: the job seeker sign-up wizard (no account yet, so a verified email code is the key)
/// and data entry (the clerk, for a worker). Nothing is saved.</summary>
[Route("api/cv-reading")]
public class CvReadingController(ICvReadingService service) : ApiControllerBase
{
    public class RegistrationCvRequest
    {
        public string Email { get; set; } = string.Empty;
        public string OtpToken { get; set; } = string.Empty;
        public IFormFile? File { get; set; }
    }

    public class CvRequest
    {
        public IFormFile? File { get; set; }
    }

    [HttpPost("registration")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.CvReading)]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> ReadForRegistration([FromForm] RegistrationCvRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0) return Respond(ServiceResult.Invalid("الملف مطلوب."));
        await using var stream = request.File.OpenReadStream();
        return Respond(await service.ReadForRegistrationAsync(
            request.Email, request.OtpToken, stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }

    [HttpPost("data-entry")]
    [RequiresPermission("dataentry.edit")]
    [EnableRateLimiting(RateLimitPolicies.CvReading)]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> ReadForDataEntry([FromForm] CvRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0) return Respond(ServiceResult.Invalid("الملف مطلوب."));
        await using var stream = request.File.OpenReadStream();
        return Respond(await service.ReadAsync(stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }
}

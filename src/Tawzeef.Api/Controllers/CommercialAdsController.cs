using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.CommercialAds;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>Advertiser self-service — api/advertiser/commercial-ads routes, mirrors
/// EmployerJobAdvertisementsController.</summary>
[Route("api/advertiser/commercial-ads")]
public class CommercialAdsController(ICommercialAdService service, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> List([FromQuery] CommercialAdQueryDto query, CancellationToken ct)
        => RespondPaged(await service.ListMineAsync(RequireUserId(), query, ct));

    [HttpGet("{id:guid}")]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        => Respond(await service.GetMineByIdAsync(RequireUserId(), id, ct));

    /// <summary>The advertiser's own ad image in any status — the public image link only serves
    /// Published ads (audit 🟡 2026-12-03).</summary>
    [HttpGet("{id:guid}/image")]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> GetImage(Guid id, CancellationToken ct)
    {
        var image = await service.GetMyImageFileAsync(RequireUserId(), id, ct);
        if (image is null) return NotFound();
        return File(image.Content, image.ContentType);
    }

    /// <summary>What the create/edit-ad form's package picker shows — the office's active packages
    /// (El-Kedseen, 2026-12-10: one office, so nothing to choose).</summary>
    [HttpGet("packages")]
    [RequiresPermission("commercialads.view")]
    public async Task<IActionResult> ListPackages(CancellationToken ct)
        => Respond(await service.ListActivePackagesAsync(ct));

    [HttpPost]
    [RequiresPermission("commercialads.create")]
    public async Task<IActionResult> Create([FromForm] CreateCommercialAdRequest request, CancellationToken ct)
    {
        if (request.Image is null || request.Image.Length == 0)
            return BadRequest(new { message = "صورة الإعلان مطلوبة." });

        var dto = new CreateCommercialAdDto
        {
            CommercialAdPackageId = request.CommercialAdPackageId,
            Title = request.Title,
            ClickThroughUrl = request.ClickThroughUrl,
        };
        await using var stream = request.Image.OpenReadStream();
        return Respond(await service.CreateAsync(
            RequireUserId(), dto, stream, request.Image.FileName, request.Image.ContentType, request.Image.Length, ct));
    }

    [HttpPut("{id:guid}")]
    [RequiresPermission("commercialads.editown")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCommercialAdDto dto, CancellationToken ct)
        => Respond(await service.UpdateAsync(RequireUserId(), id, dto, ct));

    [HttpPost("{id:guid}/submit")]
    [RequiresPermission("commercialads.submit")]
    public async Task<IActionResult> SubmitForReview(Guid id, CancellationToken ct)
        => Respond(await service.SubmitForReviewAsync(RequireUserId(), id, ct));

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
}

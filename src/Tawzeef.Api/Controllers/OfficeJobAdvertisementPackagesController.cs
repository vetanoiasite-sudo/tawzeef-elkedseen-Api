using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.CvTopUps;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>peppy-greeting-lighthouse.md's plan — each office has exactly 3 fixed job advertisement
/// packages (2026-12-06, OfficeDefaultPackages): list + edit price/duration/CV limit only.</summary>
[Route("api/office/job-advertisement-packages")]
public class OfficeJobAdvertisementPackagesController(
    IJobAdvertisementPackageService service, ICvTopUpService cvTopUps, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission("jobadvertisementpackages.view")]
    public async Task<IActionResult> List(CancellationToken ct)
        => Respond(await service.ListForOfficeAsync(RequireOfficeId(), ct));

    [HttpPut("{id:guid}")]
    [RequiresPermission("jobadvertisementpackages.manage")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateJobAdvertisementPackageDto dto, CancellationToken ct)
        => Respond(await service.UpdateAsync(RequireOfficeId(), RequireUserId(), id, dto, ct));

    /// <summary>2026-12-09: the price of one extra CV a company can buy (null = not sold).</summary>
    [HttpGet("extra-cv-price")]
    [RequiresPermission("jobadvertisementpackages.view")]
    public async Task<IActionResult> GetExtraCvPrice(CancellationToken ct)
        => Respond(await cvTopUps.GetExtraCvPriceAsync(RequireOfficeId(), ct));

    [HttpPut("extra-cv-price")]
    [RequiresPermission("jobadvertisementpackages.manage")]
    public async Task<IActionResult> SetExtraCvPrice([FromBody] ExtraCvPriceDto dto, CancellationToken ct)
        => Respond(await cvTopUps.SetExtraCvPriceAsync(RequireOfficeId(), dto, ct));

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();
}

using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.Exports;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>2026-12-10 (product owner): Excel downloads of the office's lists and its period report.
/// Each list takes the same filters as its screen and the same permission the screen needs —
/// anyone who can see a screen can download it (personal data included); the report needs
/// reports.view (مدير الخدمة and أبونا). Every download is written to the audit log.</summary>
[Route("api/office/exports")]
public class OfficeExportsController(IOfficeExportService service, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("job-seekers")]
    [RequiresPermission("jobseekers.view")]
    public async Task<IActionResult> JobSeekers([FromQuery] JobSeekerReviewQueryDto query, CancellationToken ct)
        => Excel(await service.JobSeekersAsync(RequireOfficeId(), RequireUserId(), query, ct));

    [HttpGet("employers")]
    [RequiresPermission("employers.view")]
    public async Task<IActionResult> Employers([FromQuery] EmployerReviewQueryDto query, CancellationToken ct)
        => Excel(await service.EmployersAsync(RequireOfficeId(), RequireUserId(), query, ct));

    [HttpGet("job-advertisements")]
    [RequiresPermission("jobadvertisements.review")]
    public async Task<IActionResult> JobAdvertisements([FromQuery] JobAdvertisementQueryDto query, CancellationToken ct)
        => Excel(await service.JobAdvertisementsAsync(RequireOfficeId(), RequireUserId(), query, ct));

    [HttpGet("accounts")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> Accounts([FromQuery] AccountsQueryDto query, CancellationToken ct)
        => Excel(await service.AccountsAsync(RequireOfficeId(), RequireUserId(), query, ct));

    /// <summary>"التقارير" — from/to are Egypt dates (yyyy-MM-dd), both inclusive.</summary>
    [HttpGet("report")]
    [RequiresPermission("reports.view")]
    public async Task<IActionResult> Report([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct)
        => Excel(await service.ReportAsync(RequireOfficeId(), RequireUserId(), from, to, ct));

    private IActionResult Excel(ServiceResult<ExcelFileDto> result) =>
        result.IsSuccess ? File(result.Data!.Content, ExcelFileDto.ContentType, result.Data.FileName) : Respond(result);

    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();
    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
}

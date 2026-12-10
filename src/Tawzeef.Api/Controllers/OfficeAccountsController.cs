using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.CvTopUps;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Api.Controllers;

/// <summary>The office's own "الحسابات" ledger of confirmed advertisement payments — office-scoped
/// only (2026-11-25 product decision: no cross-office/super-admin rollup).</summary>
[Route("api/office/accounts")]
public class OfficeAccountsController(
    IAccountsService service, IAdvertisementRefundService refundService, ICvTopUpService cvTopUps,
    Tawzeef.Application.Features.Courses.IOfficeCoursePaymentService coursePayments, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("payments")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> ListPayments([FromQuery] AccountsQueryDto query, CancellationToken ct)
        => RespondPaged(await service.SearchAsync(RequireOfficeId(), query, ct));

    [HttpGet("summary")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> GetSummary([FromQuery] int? year, [FromQuery] int? month, [FromQuery] int? day, CancellationToken ct)
        => Respond(await service.GetMonthSummaryAsync(RequireOfficeId(), year, month, day, ct));

    /// <summary>Not a signed, short-lived URL token — an ordinary authenticated GET, re-checking
    /// office ownership on every call, streamed through IFileStorage. Same pattern as every other
    /// private file download in this app.</summary>
    [HttpGet("payments/{id:guid}/receipt")]
    [RequiresPermission("advertisementpayments.view")]
    public Task<IActionResult> GetReceipt(Guid id, CancellationToken ct) => ReceiptAsync(id, AdvertisementKind.Job, ct);

    [HttpGet("commercial-payments/{id:guid}/receipt")]
    [RequiresPermission("advertisementpayments.view")]
    public Task<IActionResult> GetCommercialReceipt(Guid id, CancellationToken ct) => ReceiptAsync(id, AdvertisementKind.Commercial, ct);

    /// <summary>A refund's transfer image — the accountant reviews every refund (2026-12-08).</summary>
    [HttpGet("refunds/{id:guid}/receipt")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> GetRefundReceipt(Guid id, CancellationToken ct)
    {
        var result = await refundService.GetReceiptAsync(RequireOfficeId(), id, null, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>A paid CV top-up's receipt (2026-12-09).</summary>
    [HttpGet("cv-topups/{id:guid}/receipt")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> GetCvTopUpReceipt(Guid id, CancellationToken ct)
    {
        var result = await cvTopUps.GetReceiptAsync(RequireOfficeId(), id, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>El-Kedseen 2026-12-10: a course payment / refund receipt, from the accounts table.</summary>
    [HttpGet("course-payments/{id:guid}/receipt")]
    [RequiresPermission("advertisementpayments.view")]
    public async Task<IActionResult> GetCoursePaymentReceipt(Guid id, CancellationToken ct)
    {
        var file = await coursePayments.GetReceiptAsync(RequireOfficeId(), id, ct);
        return file is null ? NotFound() : File(file.Content, file.ContentType);
    }

    private async Task<IActionResult> ReceiptAsync(Guid id, AdvertisementKind kind, CancellationToken ct)
    {
        var result = await service.GetReceiptAsync(RequireOfficeId(), id, kind, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.Courses;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>El-Kedseen 2026-12-10: the public "الكورسات" section — anyone, visitors included.
/// Only published (and cancelled, opened by link) courses of the office.</summary>
[Route("api/courses")]
[AllowAnonymous]
public class CoursesController(IOfficeCourseService service) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] OfficeCourseQueryDto query, CancellationToken ct)
    {
        query.Status = null; // the office-only filter never applies here
        return RespondPaged(await service.ListPublicAsync(query, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => Respond(await service.GetPublicAsync(id, ct));

    [HttpGet("{id:guid}/images/{imageId:guid}")]
    public async Task<IActionResult> Image(Guid id, Guid imageId, CancellationToken ct)
    {
        var image = await service.GetImageAsync(id, imageId, ct);
        return image is null ? NotFound() : File(image.Content, image.ContentType);
    }
}

/// <summary>El-Kedseen 2026-12-10: the office's own courses screen — officecourses.view to see,
/// officecourses.manage (مسئول الكورسات, مدير الخدمة) to add, edit, publish, cancel and delete.</summary>
[Route("api/office/courses")]
public class OfficeCoursesController(IOfficeCourseService service, IOfficeCoursePaymentService payments, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    [RequiresPermission("officecourses.view")]
    public async Task<IActionResult> List([FromQuery] OfficeCourseQueryDto query, CancellationToken ct)
        => RespondPaged(await service.ListForOfficeAsync(RequireOfficeId(), query, ct));

    [HttpGet("{id:guid}")]
    [RequiresPermission("officecourses.view")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => Respond(await service.GetForOfficeAsync(RequireOfficeId(), id, ct));

    [HttpPost]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Create([FromBody] SaveOfficeCourseDto dto, CancellationToken ct)
        => Respond(await service.CreateAsync(RequireOfficeId(), dto, ct));

    [HttpPut("{id:guid}")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveOfficeCourseDto dto, CancellationToken ct)
        => Respond(await service.UpdateAsync(RequireOfficeId(), id, dto, ct));

    [HttpPost("{id:guid}/publish")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
        => Respond(await service.PublishAsync(RequireOfficeId(), id, ct));

    [HttpPost("{id:guid}/unpublish")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Unpublish(Guid id, CancellationToken ct)
        => Respond(await service.UnpublishAsync(RequireOfficeId(), id, ct));

    [HttpPost("{id:guid}/cancel")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
        => Respond(await service.CancelAsync(RequireOfficeId(), id, ct));

    [HttpDelete("{id:guid}")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => Respond(await service.DeleteAsync(RequireOfficeId(), id, ct));

    [HttpPost("{id:guid}/images")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> AddImage(Guid id, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { message = "الصورة مطلوبة." });
        await using var stream = file.OpenReadStream();
        return Respond(await service.AddImageAsync(RequireOfficeId(), id, stream, file.FileName, file.ContentType, file.Length, ct));
    }

    [HttpDelete("{id:guid}/images/{imageId:guid}")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> DeleteImage(Guid id, Guid imageId, CancellationToken ct)
        => Respond(await service.DeleteImageAsync(RequireOfficeId(), id, imageId, ct));

    [HttpPost("{id:guid}/images/{imageId:guid}/cover")]
    [RequiresPermission("officecourses.manage")]
    public async Task<IActionResult> SetCover(Guid id, Guid imageId, CancellationToken ct)
        => Respond(await service.SetCoverAsync(RequireOfficeId(), id, imageId, ct));

    // ───── El-Kedseen 2026-12-10: course money — محاسب الكورسات (officecoursepayments.*) ─────

    [HttpGet("{id:guid}/payments")]
    [RequiresPermission("officecoursepayments.view")]
    public async Task<IActionResult> ListPayments(Guid id, CancellationToken ct)
        => Respond(await payments.ListAsync(RequireOfficeId(), id, ct));

    [HttpPost("{id:guid}/payments")]
    [RequiresPermission("officecoursepayments.record")]
    public async Task<IActionResult> RecordPayment(Guid id, [FromForm] RecordCoursePaymentRequest request, CancellationToken ct)
    {
        var dto = new RecordOfficeCoursePaymentDto
        {
            PayerName = request.PayerName,
            PayerPhone = request.PayerPhone,
            Amount = request.Amount,
            IsRefund = request.IsRefund,
            PaidOn = request.PaidOn,
            Notes = request.Notes,
        };
        if (request.Receipt is { Length: > 0 } file)
        {
            await using var stream = file.OpenReadStream();
            return Respond(await payments.RecordAsync(RequireOfficeId(), id, RequireUserId(), dto, stream, file.FileName, file.ContentType, file.Length, ct));
        }
        return Respond(await payments.RecordAsync(RequireOfficeId(), id, RequireUserId(), dto, null, null, null, 0, ct));
    }

    [HttpDelete("{id:guid}/payments/{paymentId:guid}")]
    [RequiresPermission("officecoursepayments.record")]
    public async Task<IActionResult> DeletePayment(Guid id, Guid paymentId, CancellationToken ct)
        => Respond(await payments.DeleteAsync(RequireOfficeId(), id, paymentId, ct));

    [HttpGet("{id:guid}/payments/{paymentId:guid}/receipt")]
    [RequiresPermission("officecoursepayments.view")]
    public async Task<IActionResult> PaymentReceipt(Guid id, Guid paymentId, CancellationToken ct)
    {
        var file = await payments.GetReceiptAsync(RequireOfficeId(), paymentId, ct);
        return file is null ? NotFound() : File(file.Content, file.ContentType);
    }

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();
}

/// <summary>El-Kedseen 2026-12-10: the course payment form (multipart, optional receipt photo).</summary>
public class RecordCoursePaymentRequest
{
    [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "اسم اللي دفع مطلوب."), System.ComponentModel.DataAnnotations.MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string PayerName { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.MaxLength(30, ErrorMessage = "رقم التليفون طويل أكتر من اللازم.")]
    public string? PayerPhone { get; set; }

    [System.ComponentModel.DataAnnotations.Range(0.01, 1_000_000, ErrorMessage = "المبلغ غير صحيح.")]
    public decimal Amount { get; set; }

    public bool IsRefund { get; set; }
    public DateOnly? PaidOn { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(500, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }

    public IFormFile? Receipt { get; set; }
}

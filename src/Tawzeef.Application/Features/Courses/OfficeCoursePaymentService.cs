using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Courses;

public class OfficeCoursePaymentDto
{
    public Guid Id { get; set; }
    public string PayerName { get; set; } = string.Empty;
    public string? PayerPhone { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";
    public bool IsRefund { get; set; }
    public DateTime PaidAt { get; set; }
    public string? Notes { get; set; }
    /// <summary>Authenticated API path — null when no receipt photo was attached.</summary>
    public string? ReceiptUrl { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}

public class OfficeCoursePaymentsDto
{
    public List<OfficeCoursePaymentDto> Items { get; set; } = [];
    public decimal TotalPaid { get; set; }
    public decimal TotalRefunded { get; set; }
    public decimal Net { get; set; }
    public int PaymentsCount { get; set; }
}

public class RecordOfficeCoursePaymentDto
{
    [Required(ErrorMessage = "اسم اللي دفع مطلوب."), MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string PayerName { get; set; } = string.Empty;

    [MaxLength(30, ErrorMessage = "رقم التليفون طويل أكتر من اللازم.")]
    public string? PayerPhone { get; set; }

    [Range(0.01, 1_000_000, ErrorMessage = "المبلغ غير صحيح.")]
    public decimal Amount { get; set; }

    public bool IsRefund { get; set; }

    /// <summary>Egypt date the money was received / returned; empty = today.</summary>
    public DateOnly? PaidOn { get; set; }

    [MaxLength(500, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }
}

public interface IOfficeCoursePaymentService
{
    Task<ServiceResult<OfficeCoursePaymentsDto>> ListAsync(Guid officeId, Guid courseId, CancellationToken ct = default);
    Task<ServiceResult<OfficeCoursePaymentsDto>> RecordAsync(
        Guid officeId, Guid courseId, Guid userId, RecordOfficeCoursePaymentDto dto,
        Stream? receipt, string? receiptName, string? receiptType, long receiptSize, CancellationToken ct = default);
    Task<ServiceResult<OfficeCoursePaymentsDto>> DeleteAsync(Guid officeId, Guid courseId, Guid paymentId, CancellationToken ct = default);
    Task<OfficeCourseImageFileDto?> GetReceiptAsync(Guid officeId, Guid paymentId, CancellationToken ct = default);
}

/// <summary>El-Kedseen 2026-12-10: محاسب الكورسات records course money (OfficeCoursePayment's doc
/// comment). A refund can't be more than what the course has taken in so far.</summary>
public class OfficeCoursePaymentService(IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration) : IOfficeCoursePaymentService
{
    private static readonly string[] ReceiptTypes = ["image/jpeg", "image/png", "image/webp", "application/pdf"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<OfficeCoursePaymentsDto>> ListAsync(Guid officeId, Guid courseId, CancellationToken ct = default)
    {
        if (!await CourseExistsAsync(officeId, courseId, ct)) return ServiceResult<OfficeCoursePaymentsDto>.NotFound("الكورس ده مش موجود.");
        return ServiceResult<OfficeCoursePaymentsDto>.Success(await BuildAsync(courseId, ct));
    }

    public async Task<ServiceResult<OfficeCoursePaymentsDto>> RecordAsync(
        Guid officeId, Guid courseId, Guid userId, RecordOfficeCoursePaymentDto dto,
        Stream? receipt, string? receiptName, string? receiptType, long receiptSize, CancellationToken ct = default)
    {
        if (!await CourseExistsAsync(officeId, courseId, ct)) return ServiceResult<OfficeCoursePaymentsDto>.NotFound("الكورس ده مش موجود.");
        if (string.IsNullOrWhiteSpace(dto.PayerName)) return ServiceResult<OfficeCoursePaymentsDto>.Invalid("اسم اللي دفع مطلوب.");
        if (dto.Amount <= 0) return ServiceResult<OfficeCoursePaymentsDto>.Invalid("المبلغ لازم يكون أكبر من صفر.");

        var today = DateOnly.FromDateTime(EgyptTime.Now);
        var day = dto.PaidOn ?? today;
        if (day > today) return ServiceResult<OfficeCoursePaymentsDto>.Invalid("التاريخ ميبقاش بعد النهارده.");

        if (dto.IsRefund)
        {
            var current = await BuildAsync(courseId, ct);
            if (dto.Amount > current.Net)
                return ServiceResult<OfficeCoursePaymentsDto>.Invalid($"الاسترداد أكبر من صافي فلوس الكورس ({current.Net:0.##} جنيه).");
        }

        string? key = null;
        if (receipt is not null)
        {
            if (!ReceiptTypes.Contains(receiptType ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                return ServiceResult<OfficeCoursePaymentsDto>.Invalid("الإيصال لازم يكون صورة (JPG أو PNG أو WEBP) أو PDF.");
            var max = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
            if (receiptSize <= 0 || receiptSize > max)
                return ServiceResult<OfficeCoursePaymentsDto>.Invalid($"حجم الإيصال كبير — الحد الأقصى {max / (1024 * 1024)} ميجابايت.");
            key = await fileStorage.SaveAsync(receipt, receiptName ?? "receipt", receiptType!, ct);
        }

        await uow.Repository<OfficeCoursePayment>().AddAsync(new OfficeCoursePayment
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            CourseId = courseId,
            PayerName = dto.PayerName.Trim(),
            PayerPhone = string.IsNullOrWhiteSpace(dto.PayerPhone) ? null : dto.PayerPhone.Trim(),
            Amount = decimal.Round(dto.Amount, 2),
            IsRefund = dto.IsRefund,
            // Noon of the chosen Egypt day: the day (and its month in the accounts) can't shift.
            PaidAt = day == today ? DateTime.UtcNow : EgyptTime.ToUtc(day.ToDateTime(new TimeOnly(12, 0))),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
            ReceiptStorageKey = key,
            ReceiptOriginalFileName = key is null ? null : receiptName,
            ReceiptContentType = key is null ? null : receiptType,
            RecordedBy = userId,
        }, ct);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCoursePaymentsDto>.Success(await BuildAsync(courseId, ct));
    }

    /// <summary>For a wrong entry — it leaves the course, the accounts and the reports.</summary>
    public async Task<ServiceResult<OfficeCoursePaymentsDto>> DeleteAsync(Guid officeId, Guid courseId, Guid paymentId, CancellationToken ct = default)
    {
        var payment = await uow.Repository<OfficeCoursePayment>().FindAsync(
            p => p.Id == paymentId && p.CourseId == courseId && p.OfficeId == officeId && p.IsActive, ct: ct);
        if (payment is null) return ServiceResult<OfficeCoursePaymentsDto>.NotFound("الدفعة دي مش موجودة.");

        if (!payment.IsRefund)
        {
            var current = await BuildAsync(courseId, ct);
            if (current.Net - payment.Amount < 0)
                return ServiceResult<OfficeCoursePaymentsDto>.Invalid("امسح الاسترداد الأول — من غير الدفعة دي الاستردادات هتبقى أكبر من الفلوس اللي دخلت.");
        }

        payment.IsActive = false;
        uow.Repository<OfficeCoursePayment>().Update(payment);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCoursePaymentsDto>.Success(await BuildAsync(courseId, ct));
    }

    public async Task<OfficeCourseImageFileDto?> GetReceiptAsync(Guid officeId, Guid paymentId, CancellationToken ct = default)
    {
        var payment = await uow.Repository<OfficeCoursePayment>().FindAsync(p => p.Id == paymentId && p.OfficeId == officeId, ct: ct);
        if (payment?.ReceiptStorageKey is null) return null;
        return new OfficeCourseImageFileDto
        {
            Content = await fileStorage.OpenReadAsync(payment.ReceiptStorageKey, ct),
            ContentType = payment.ReceiptContentType ?? "application/octet-stream",
        };
    }

    private Task<bool> CourseExistsAsync(Guid officeId, Guid courseId, CancellationToken ct) =>
        uow.Repository<OfficeCourse>().AnyAsync(c => c.Id == courseId && c.OfficeId == officeId && c.IsActive, ct);

    private async Task<OfficeCoursePaymentsDto> BuildAsync(Guid courseId, CancellationToken ct)
    {
        var payments = (await uow.Repository<OfficeCoursePayment>().ListAsync(p => p.CourseId == courseId && p.IsActive, ct: ct))
            .OrderByDescending(p => p.PaidAt).ToList();
        var staffIds = payments.Select(p => p.RecordedBy).Distinct().ToList();
        var names = staffIds.Count == 0 ? [] :
            (await uow.Repository<ApplicationUser>().ListAsync(u => staffIds.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);

        var paid = payments.Where(p => !p.IsRefund).Sum(p => p.Amount);
        var refunded = payments.Where(p => p.IsRefund).Sum(p => p.Amount);
        return new OfficeCoursePaymentsDto
        {
            Items = payments.Select(p => new OfficeCoursePaymentDto
            {
                Id = p.Id,
                PayerName = p.PayerName,
                PayerPhone = p.PayerPhone,
                Amount = p.Amount,
                Currency = p.Currency,
                IsRefund = p.IsRefund,
                PaidAt = p.PaidAt,
                Notes = p.Notes,
                // The course screen's own route (officecoursepayments.view); the accounts table uses
                // /api/office/accounts/course-payments/{id}/receipt (advertisementpayments.view).
                ReceiptUrl = p.ReceiptStorageKey is null ? null : $"/api/office/courses/{courseId}/payments/{p.Id}/receipt",
                RecordedByName = names.GetValueOrDefault(p.RecordedBy, string.Empty),
            }).ToList(),
            TotalPaid = paid,
            TotalRefunded = refunded,
            Net = paid - refunded,
            PaymentsCount = payments.Count(p => !p.IsRefund),
        };
    }
}

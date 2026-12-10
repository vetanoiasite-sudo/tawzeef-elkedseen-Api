using Tawzeef.Domain.Common;

namespace Tawzeef.Domain.Entities.Courses;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): money received for an office course — or a refund of it
/// (IsRefund). Registration and payment still happen outside the platform (phone / WhatsApp / form);
/// the office's "محاسب الكورسات" records each payment here afterwards (who paid, how much, when, the
/// receipt photo). It shows in the office's accounts ("الحسابات المالية") and the Excel report next
/// to the ad money; a refund appears in red and is deducted from the totals.
/// </summary>
public class OfficeCoursePayment : IEntity
{
    public Guid Id { get; set; }
    public Guid OfficeId { get; set; }
    public Guid CourseId { get; set; }

    public string PayerName { get; set; } = string.Empty;
    public string? PayerPhone { get; set; }

    /// <summary>Always positive — IsRefund says which way the money went.</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";
    public bool IsRefund { get; set; }

    /// <summary>When the money was received / returned (UTC; noon of the Egypt day the accountant picked).</summary>
    public DateTime PaidAt { get; set; }
    public string? Notes { get; set; }

    /// <summary>Optional receipt / transfer photo (private file, served to the office only).</summary>
    public string? ReceiptStorageKey { get; set; }
    public string? ReceiptOriginalFileName { get; set; }
    public string? ReceiptContentType { get; set; }

    public Guid RecordedBy { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;
}

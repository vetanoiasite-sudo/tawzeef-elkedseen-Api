using Tawzeef.Domain.Common;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Domain.Entities.JobAdvertisements;

/// <summary>Confirmed 2026-12-09 (product owner): a company that used up its package's CVs on a paid
/// ad can see more — either by upgrading the ad to a higher package of the same office (pays the
/// price difference, gets the higher CV limit and the extra days) or by buying a number of extra
/// CVs at the office's per-CV price (EmploymentOffice.ExtraCvPrice). The company requests it; the
/// office confirms the payment with the receipt (like the ad's own payment) and only then the ad's
/// limit changes. Paid rows show in the office accounts ledger.</summary>
public class JobAdvertisementCvTopUp : IEntity
{
    public Guid Id { get; set; }

    public Guid OfficeId { get; set; }
    public Guid EmployerId { get; set; }
    public Guid JobAdvertisementId { get; set; }

    public CvTopUpKind Kind { get; set; }

    /// <summary>PackageUpgrade only: the package the ad moves to.</summary>
    public Guid? ToPackageId { get; set; }
    public string? ToPackageName { get; set; }

    /// <summary>ExtraCvs: how many CVs are bought. PackageUpgrade: null (the new package's limit).</summary>
    public int? ExtraCvCount { get; set; }

    /// <summary>PackageUpgrade only: days added to ExpiresAt (difference between the packages).</summary>
    public int ExtraDays { get; set; }

    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";

    public CvTopUpStatus Status { get; set; } = CvTopUpStatus.Pending;
    public Guid RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

    public DateTime? PaidAt { get; set; }
    public Guid? RecordedBy { get; set; }
    public string? ReceiptStorageKey { get; set; }
    public string? ReceiptOriginalFileName { get; set; }
    public string? ReceiptContentType { get; set; }

    /// <summary>The ad's CV limit before / after the confirmation (null = unlimited).</summary>
    public int? CvViewLimitBefore { get; set; }
    public int? CvViewLimitAfter { get; set; }

    public DateTime? DecidedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? RejectionReason { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;
}

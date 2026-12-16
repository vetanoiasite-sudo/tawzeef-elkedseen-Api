using System.ComponentModel.DataAnnotations;
using Tawzeef.Application.Features.CommercialAdPackages;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.CommercialAds;

public class CreateCommercialAdDto
{
    /// <summary>Confirmed 2026-11-30: the advertiser picks the package themselves while filling in
    /// the ad's own details — not the office at payment-confirm time (the job-ad-packages flow's
    /// pattern, reversed on purpose for this feature per explicit product decision). Must belong to
    /// the office and be IsActive (CommercialAdService.CreateAsync). El-Kedseen (2026-12-10): no
    /// OfficeId anymore — one office only (TheOffice).</summary>
    [Required(ErrorMessage = "لازم تختار باقة.")]
    public Guid CommercialAdPackageId { get; set; }

    [Required(ErrorMessage = "عنوان الإعلان مطلوب."), MaxLength(200, ErrorMessage = "عنوان الإعلان طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000, ErrorMessage = "الرابط طويل أكتر من اللازم."), Url(ErrorMessage = "الرابط ده مش صحيح.")]
    public string? ClickThroughUrl { get; set; }
}

/// <summary>Full-replace PUT, same convention as every other profile-update DTO in this
/// codebase. Only reachable while the ad is still Draft/Rejected (CommercialAdService.UpdateAsync),
/// so re-picking the package here is still "before submission", not after.</summary>
public class UpdateCommercialAdDto
{
    [Required(ErrorMessage = "لازم تختار باقة.")]
    public Guid CommercialAdPackageId { get; set; }

    [Required(ErrorMessage = "عنوان الإعلان مطلوب."), MaxLength(200, ErrorMessage = "عنوان الإعلان طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000, ErrorMessage = "الرابط طويل أكتر من اللازم."), Url(ErrorMessage = "الرابط ده مش صحيح.")]
    public string? ClickThroughUrl { get; set; }
}

public class CommercialAdReasonDto
{
    // 500 = CommercialAds.RejectionReason's column length — 1000 here let 501–1000 chars fail as a 500.
    [Required(ErrorMessage = "السبب مطلوب."), MaxLength(500, ErrorMessage = "السبب طويل أكتر من اللازم (500 حرف بحد أقصى).")]
    public string Reason { get; set; } = string.Empty;
}

public class CommercialAdPaymentDto
{
    /// <summary>Paid at a price that's no longer the package's current one (2026-12-03).</summary>
    public bool IsOldPrice { get; set; }
    public decimal? CurrentPackagePrice { get; set; }
    public Guid Id { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public DateTime? PaidAt { get; set; }
    public string ReceiptUrl { get; set; } = string.Empty;

    /// <summary>The refund made against this payment, if any (2026-12-08).</summary>
    public RefundDto? Refund { get; set; }
}

public class CommercialAdListItemDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Only populated on the office review queue — the advertiser's own list already
    /// knows whose ads they are.</summary>
    public string? AdvertiserDisplayName { get; set; }

    public Guid OfficeId { get; set; }
    public string? OfficeName { get; set; }

    /// <summary>The package the advertiser picked at creation — set from the moment the ad is a
    /// Draft, long before any payment (CommercialAd.CommercialAdPackageId's doc comment).</summary>
    public CommercialAdPackageDto? Package { get; set; }

    /// <summary>Office queue only (2026-12-08): payment confirmed / refunded — drives the card's
    /// refund button.</summary>
    public bool IsPaid { get; set; }
    public bool IsRefunded { get; set; }
    public decimal? PaidAmount { get; set; }
    public string? PaidCurrency { get; set; }
}

public class CommercialAdDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ImageUrl { get; set; } = string.Empty;
    public string? ClickThroughUrl { get; set; }

    public string Status { get; set; } = string.Empty;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    public Guid OfficeId { get; set; }
    public string? OfficeName { get; set; }
    public string? AdvertiserDisplayName { get; set; }

    public CommercialAdPaymentDto? Payment { get; set; }

    /// <summary>EmploymentOffice.PaymentContactPhone's doc comment — lets the advertiser's own ad
    /// detail page show who to pay while the ad is approved and awaiting payment, not just in the
    /// one-time approval notification.</summary>
    public string? OfficePaymentContactPhone { get; set; }

    /// <summary>2026-12-16 (product owner): an ad that went to the office can't be edited by the
    /// advertiser — the page says to call the office instead, on this number. Advertiser view only.</summary>
    public string? OfficePhone { get; set; }

    /// <summary>The package the advertiser picked at creation — present from the Draft stage
    /// onward, independent of payment status.</summary>
    public CommercialAdPackageDto? Package { get; set; }

    /// <summary>Snapshotted from Package.Level at payment-confirm time — null until paid/published,
    /// and frozen from then on even if the office later edits/deactivates the package (same
    /// snapshot principle as JobAdvertisement.CvViewLimit).</summary>
    public int? PlacementLevel { get; set; }

    /// <summary>Office view only (2026-12-15): the image's size, read from the stored file, so the
    /// reviewer sees a warning on an image below the 800×250 minimum (ImageDimensions). Images
    /// uploaded before the minimum existed may be smaller. Null when the size can't be read.</summary>
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
    public bool ImageTooSmall { get; set; }
}

public class PublicCommercialAdDto
{
    public Guid Id { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string? ClickThroughUrl { get; set; }
}

public class CommercialAdQueryDto
{
    public CommercialAdStatus? Status { get; set; }
    /// <summary>2026-12-15 (UX review): the office list's search box — OfficeListSearch.</summary>
    public string? Search { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

public class CommercialAdImageFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

public class CommercialAdReceiptFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

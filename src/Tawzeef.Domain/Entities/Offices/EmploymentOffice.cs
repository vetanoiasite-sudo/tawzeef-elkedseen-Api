using Tawzeef.Domain.Common;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Domain.Entities.Offices;

/// <summary>The tenant. DATABASE_DOCUMENTATION.md §3.</summary>
public class EmploymentOffice : IEntity
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? ArName { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Address { get; set; }

    /// <summary>Added 2026-12-02 alongside Platform.City — City below now cascades on this instead
    /// of duplicating the governorate list itself.</summary>
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>Confirmed 2026-12-01: a number specifically for ad-payment inquiries, separate
    /// from the office's general <see cref="Phone"/> (front desk vs. accounts) — shown to the
    /// employer/advertiser once their ad is approved and awaiting payment, both in the approval
    /// notification text and on the ad's own detail page. Optional: an office that hasn't set one
    /// yet just gets the plain approval message, no broken placeholder.</summary>
    public string? PaymentContactPhone { get; set; }

    /// <summary>2026-12-09: the price of one extra CV a company can buy for a paid job ad
    /// (JobAdvertisementCvTopUp, ExtraCvs). Null = the office doesn't sell extra CVs (upgrading
    /// to a higher package is still possible). Currency EGP, like the packages.</summary>
    public decimal? ExtraCvPrice { get; set; }

    /// <summary>El-Kedseen, 2026-12-10 (product owner): the office reviews only during working
    /// hours, Egypt time, every day — whole hours, start inclusive / end exclusive (8 → 23 means
    /// 8:00 AM to 11:00 PM; 24 = midnight). Anything sent for review outside them shows a warning
    /// (OfficeWorkingHours). Set by the service manager (مدير الخدمة) only; default 8 AM–11 PM
    /// (migration OfficeWorkingHours gives existing offices the same).</summary>
    public int WorkingHoursStart { get; set; } = OfficeWorkingHoursDefaults.Start;
    public int WorkingHoursEnd { get; set; } = OfficeWorkingHoursDefaults.End;

    public OfficeStatus Status { get; set; } = OfficeStatus.Active;

    /// <summary>Office photo/logo — public, no review workflow, same reasoning as
    /// Employer.LogoStorageKey: served through an [AllowAnonymous] endpoint since it's meant to
    /// be publicly visible. A new upload just replaces the previous one.</summary>
    public string? LogoStorageKey { get; set; }
    public string? LogoOriginalFileName { get; set; }
    public string? LogoContentType { get; set; }

    /// <summary>peppy-greeting-lighthouse.md's plan — last time the office's whole staff was
    /// nudged about a backlog of unreviewed job seekers/employers/job ads. Combined into one
    /// reminder across all three instead of three separate notifications.</summary>
    public DateTime? PendingReviewLastNotifiedAt { get; set; }

    /// <summary>Last time the office's whole staff was reminded to review the month's accounts —
    /// deliberately all staff for now, not scoped to a future "accounts" role (see
    /// INotificationService.CreateForOfficeMembersWithPermissionAsync).</summary>
    public DateTime? AccountsReviewLastNotifiedAt { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<UserOfficeMembership> Memberships { get; set; } = new List<UserOfficeMembership>();
}

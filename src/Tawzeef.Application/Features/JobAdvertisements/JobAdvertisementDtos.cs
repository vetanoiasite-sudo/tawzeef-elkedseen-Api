using System.ComponentModel.DataAnnotations;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobAdvertisements;

public class CreateJobAdvertisementDto
{
    /// <summary>Which of the employer's own Approved offices this ad posts through — required
    /// since an employer may now be approved at several offices (confirmed 2026-11-24,
    /// EmployerOfficeApplication's doc comment); a single-office employer still has to pass their
    /// one office's id, the frontend just doesn't need to show a picker for it.</summary>
    [Required(ErrorMessage = "لازم تحدد المكتب.")]
    public Guid OfficeId { get; set; }

    /// <summary>Confirmed 2026-11-30: the employer picks the package themselves while filling in
    /// the ad's own details — not the office at payment-confirm time (reversed from how this used
    /// to work, same direction as the commercial-ads feature's own package-selection flow). Must
    /// belong to the chosen OfficeId and be IsActive (JobAdvertisementService.CreateAsync).</summary>
    [Required(ErrorMessage = "لازم تختار باقة.")]
    public Guid JobAdvertisementPackageId { get; set; }

    [Required(ErrorMessage = "عنوان الوظيفة مطلوب."), MaxLength(200, ErrorMessage = "عنوان الوظيفة طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    [MaxLength(4000, ErrorMessage = "وصف الوظيفة طويل أكتر من اللازم.")]
    public string? Description { get; set; }

    [MaxLength(300, ErrorMessage = "العنوان طويل أكتر من اللازم.")]
    public string? Address { get; set; }

    /// <summary>Confirmed 2026-12-02: the employer picks from the fixed JobCategory list —
    /// validated in JobAdvertisementRequirements.</summary>
    [Required(ErrorMessage = "لازم تختار التخصص.")]
    public Guid? CategoryId { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المحافظة طويل أكتر من اللازم.")]
    public string? Governorate { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المدينة طويل أكتر من اللازم.")]
    public string? City { get; set; }

    /// <summary>The minimum salary (2026-12-03: no maximum anymore).</summary>
    [Range(0, 100_000_000, ErrorMessage = "الراتب مش صحيح.")]
    public decimal? SalaryMin { get; set; }
    public int VacancyCount { get; set; } = 1;

    /// <summary>2026-12-03 job terms (JobAdvertisementTerms). Null keeps the ad's current terms.</summary>
    public JobAdTermsInputDto? Terms { get; set; }

    /// <summary>Must be an active JobTitleOption of the chosen category, when set.</summary>
    [MaxLength(200, ErrorMessage = "المسمى الوظيفي طويل أكتر من اللازم.")]
    public string? RequiredJobTitle { get; set; }

    public CareerLevel? RequiredCareerLevel { get; set; }

    /// <summary>Silently dropped unless the category is engineering (JobCategorySeed.EngineeringCategoryName).</summary>
    public DetailedCareerLevel? RequiredDetailedCareerLevel { get; set; }
    public bool RequiredComputerSkills { get; set; }
    public RequiredEducationLevel? RequiredEducationLevel { get; set; }

    public ConscriptionRequirement? RequiredConscription { get; set; }

    [MaxLength(10, ErrorMessage = "عدد اللغات المطلوبة أكتر من اللازم.")]
    public List<JobAdvertisementLanguageRequirementInputDto> RequiredLanguages { get; set; } = [];
}

public class JobAdvertisementLanguageRequirementInputDto
{
    public LanguageCode LanguageCode { get; set; }
    public LanguageProficiencyLevel MinLevel { get; set; }
}

public class JobAdvertisementLanguageRequirementDto
{
    public string LanguageCode { get; set; } = string.Empty;
    public string MinLevel { get; set; } = string.Empty;
}

/// <summary>Full-replace PUT, same convention as every other profile-update DTO in this
/// codebase — the frontend form must pre-populate every field as defaultValues.</summary>
public class UpdateJobAdvertisementDto : CreateJobAdvertisementDto;

public class JobAdvertisementReasonDto
{
    [Required(ErrorMessage = "السبب مطلوب."), MaxLength(1000, ErrorMessage = "السبب طويل أكتر من اللازم.")]
    public string Reason { get; set; } = string.Empty;
}

public class AdvertisementPaymentDto
{
    /// <summary>Paid at a price that's no longer the package's current one — shown as "سعر قديم"
    /// (product owner, 2026-12-03), with the current price for comparison.</summary>
    public bool IsOldPrice { get; set; }
    public decimal? CurrentPackagePrice { get; set; }
    public Guid Id { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public DateTime? PaidAt { get; set; }

    /// <summary>A relative, authenticated API path (GET /api/office/accounts/payments/{id}/receipt)
    /// — the same "ordinary authenticated GET, re-checked every call" pattern as every other
    /// private file in this app. Always set once a payment exists (the receipt is required).</summary>
    public string ReceiptUrl { get; set; } = string.Empty;

    /// <summary>The refund made against this payment, if any (2026-12-08).</summary>
    public RefundDto? Refund { get; set; }
}

public class JobAdvertisementListItemDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? City { get; set; }

    /// <summary>Null only for old drafts that predate the required category (JobAdvertisement.CategoryId).</summary>
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }

    public string Status { get; set; } = string.Empty;
    public int VacancyCount { get; set; }
    public string? RequiredJobTitle { get; set; }
    public string? RequiredCareerLevel { get; set; }
    public string? RequiredDetailedCareerLevel { get; set; }
    public bool RequiredComputerSkills { get; set; }
    public string? RequiredEducationLevel { get; set; }
    public string? RequiredExperience { get; set; }
    public string? RequiredConscription { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    /// <summary>2026-12-09: the 3-day payment deadline (null once paid) and when the ad was stopped
    /// for non-payment (UnpaidJobAdvertisements).</summary>
    public DateTime? PaymentDueAt { get; set; }
    public DateTime? StoppedForNonPaymentAt { get; set; }

    /// <summary>Only populated on the office review queue — the employer's own list already knows
    /// whose ads they are.</summary>
    public string? EmployerDisplayName { get; set; }

    /// <summary>Which of the employer's offices this ad posts through — shown on the employer's own
    /// list now that an employer may post through several (confirmed 2026-11-24).</summary>
    public Guid OfficeId { get; set; }
    public string? OfficeName { get; set; }

    /// <summary>The package the employer picked at creation — present from Draft onward, independent
    /// of approval/payment status (confirmed 2026-11-30: the employer chooses, not the office).</summary>
    public JobAdvertisementPackageDto? Package { get; set; }

    /// <summary>Office queue only (2026-12-08): payment confirmed / refunded — drives the card's
    /// refund button.</summary>
    public bool IsPaid { get; set; }
    public bool IsRefunded { get; set; }
    public decimal? PaidAmount { get; set; }
    public string? PaidCurrency { get; set; }
}

public class JobAdvertisementDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Address { get; set; }

    /// <summary>Null only for old drafts that predate the required category — approval is blocked
    /// until it's set (JobAdvertisementReviewService.ApproveAsync).</summary>
    public Guid? CategoryId { get; set; }
    public string? CategoryName { get; set; }

    public string? Governorate { get; set; }
    public string? City { get; set; }
    public decimal? SalaryMin { get; set; }
    public int VacancyCount { get; set; }
    public JobAdTermsDto Terms { get; set; } = new();

    public string? RequiredJobTitle { get; set; }
    public string? RequiredCareerLevel { get; set; }
    public string? RequiredDetailedCareerLevel { get; set; }
    public bool RequiredComputerSkills { get; set; }
    public string? RequiredEducationLevel { get; set; }
    public string? RequiredConscription { get; set; }
    public List<JobAdvertisementLanguageRequirementDto> RequiredLanguages { get; set; } = [];

    public string Status { get; set; } = string.Empty;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    /// <summary>2026-12-09: the 3-day payment deadline (null once paid) and when the ad was stopped
    /// for non-payment (UnpaidJobAdvertisements).</summary>
    public DateTime? PaymentDueAt { get; set; }
    public DateTime? StoppedForNonPaymentAt { get; set; }

    /// <summary>Which of the employer's offices this ad posts through — shown now that an employer
    /// may post through several (confirmed 2026-11-24).</summary>
    public Guid OfficeId { get; set; }
    public string? OfficeName { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? RenewedFromAdvertisementId { get; set; }

    public string? EmployerDisplayName { get; set; }

    /// <summary>The company account that created the ad (employer's own view, 2026-12-08).</summary>
    public string? CreatedByName { get; set; }

    public AdvertisementPaymentDto? Payment { get; set; }

    /// <summary>EmploymentOffice.PaymentContactPhone's doc comment — lets the employer's own ad
    /// detail page show who to pay while the ad is published but payment isn't confirmed yet, not
    /// just in the one-time approval notification.</summary>
    public string? OfficePaymentContactPhone { get; set; }

    /// <summary>The package the employer picked at creation — present from Draft onward,
    /// independent of approval/payment status.</summary>
    public JobAdvertisementPackageDto? Package { get; set; }

    /// <summary>Snapshotted from Package.CvViewLimit at creation time (confirmed 2026-11-30 — no
    /// longer at payment time) — null means unlimited. See JobAdvertisement.CvViewLimit.</summary>
    public int? CvViewLimit { get; set; }
    public int CvViewsUsed { get; set; }
}

public class JobAdvertisementQueryDto
{
    public JobAdvertisementStatus? Status { get; set; }

    /// <summary>Confirmed 2026-11-30: the office dashboard's "awaiting payment" stat — Published ads
    /// with no Paid AdvertisementPayment yet (replaces the old ApprovedAwaitingPayment status
    /// filter, now that approval publishes directly). Combine with Status=Published.</summary>
    public bool? AwaitingPaymentOnly { get; set; }

    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

public class JobCategoryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
}

/// <summary>Confirmed 2026-12-02: the office can only pick from the fixed category list — same
/// validation as the employer's own pick (JobAdvertisementRequirements).</summary>
public class AssignJobCategoryDto
{
    [Required(ErrorMessage = "لازم تختار التخصص.")]
    public Guid? CategoryId { get; set; }

    [MaxLength(200, ErrorMessage = "المسمى الوظيفي طويل أكتر من اللازم.")]
    public string? RequiredJobTitle { get; set; }
}

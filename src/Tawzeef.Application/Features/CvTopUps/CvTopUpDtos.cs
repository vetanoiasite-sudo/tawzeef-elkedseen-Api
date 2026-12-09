using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.CvTopUps;

/// <summary>What a company can do to see more CVs on one of its ads (2026-12-09).</summary>
public class CvTopUpOptionsDto
{
    /// <summary>False when nothing can be requested now — Reason says why (not paid yet, ended,
    /// unlimited already, a request is already waiting).</summary>
    public bool CanRequest { get; set; }
    public string? Reason { get; set; }

    /// <summary>The ad's current limit (null = unlimited) and how many are used.</summary>
    public int? CvViewLimit { get; set; }
    public int CvViewsUsed { get; set; }

    public List<CvUpgradeOptionDto> Upgrades { get; set; } = [];

    /// <summary>The office's price for one extra CV; null = the office doesn't sell extra CVs.</summary>
    public decimal? ExtraCvPrice { get; set; }
    public string Currency { get; set; } = "EGP";

    public string? OfficePaymentContactPhone { get; set; }

    public CvTopUpDto? Pending { get; set; }
    public List<CvTopUpDto> History { get; set; } = [];
}

public class CvUpgradeOptionDto
{
    public Guid PackageId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Null = unlimited.</summary>
    public int? CvViewLimit { get; set; }
    public int DurationDays { get; set; }
    public int ExtraDays { get; set; }
    /// <summary>The price difference the company pays.</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";
}

public class CvTopUpDto
{
    public Guid Id { get; set; }
    public Guid JobAdvertisementId { get; set; }
    /// <summary>"PackageUpgrade" | "ExtraCvs"</summary>
    public string Kind { get; set; } = string.Empty;
    public string? ToPackageName { get; set; }
    public int? ExtraCvCount { get; set; }
    public int ExtraDays { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";
    /// <summary>"Pending" | "Paid" | "Cancelled" | "Rejected"</summary>
    public string Status { get; set; } = string.Empty;
    public DateTime RequestedAt { get; set; }
    public string? RequestedByName { get; set; }
    public DateTime? PaidAt { get; set; }
    public int? CvViewLimitBefore { get; set; }
    public int? CvViewLimitAfter { get; set; }
    public string? RejectionReason { get; set; }
    public string? ReceiptUrl { get; set; }
}

public class RequestCvTopUpDto
{
    /// <summary>"PackageUpgrade" | "ExtraCvs"</summary>
    [Required(ErrorMessage = "اختار نوع الزيادة.")]
    public string Kind { get; set; } = string.Empty;

    public Guid? ToPackageId { get; set; }

    [Range(1, 500, ErrorMessage = "عدد الـ CVs لازم يكون من 1 لـ 500.")]
    public int? ExtraCvCount { get; set; }
}

public class RejectCvTopUpDto
{
    [Required(ErrorMessage = "اكتب السبب.")]
    [MaxLength(500, ErrorMessage = "السبب طويل أكتر من اللازم.")]
    public string Reason { get; set; } = string.Empty;
}

public class ExtraCvPriceDto
{
    /// <summary>Null = the office doesn't sell extra CVs.</summary>
    [Range(typeof(decimal), "0.01", "100000", ErrorMessage = "السعر لازم يكون أكبر من صفر.")]
    public decimal? ExtraCvPrice { get; set; }
    public string Currency { get; set; } = "EGP";
}

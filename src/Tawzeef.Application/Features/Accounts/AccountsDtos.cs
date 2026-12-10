namespace Tawzeef.Application.Features.Accounts;

/// <summary>Defaults to the current month server-side when Year/Month are both omitted
/// (2026-11-25 product decision: "this month, last month, and so on"). Day narrows it to one day
/// of that month (2026-12-08: "حسابات اليوم").</summary>
public class AccountsQueryDto
{
    public int? Year { get; set; }

    /// <summary>1-12.</summary>
    public int? Month { get; set; }

    /// <summary>1-31, optional — one day of the month.</summary>
    public int? Day { get; set; }

    /// <summary>Searches the payer (employer / advertiser) name.</summary>
    public string? EmployerName { get; set; }

    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

public static class AccountsEntryKinds
{
    public const string JobAdPayment = "JobAdPayment";
    public const string CommercialAdPayment = "CommercialAdPayment";
    public const string Refund = "Refund";
    /// <summary>2026-12-09: a paid package upgrade / extra CVs on a job ad (JobAdvertisementCvTopUp).</summary>
    public const string CvTopUp = "CvTopUp";
    /// <summary>El-Kedseen 2026-12-10: money for an office course (OfficeCoursePayment, AdKind "Course").
    /// A course refund is a plain Refund row with AdKind "Course".</summary>
    public const string CoursePayment = "CoursePayment";
}

/// <summary>One row of the office's own "الحسابات المالية" ledger (2026-12-08): money in from a
/// job-ad or commercial-ad payment, or money out from a refund (Amount negative). Office-scoped
/// only, never another office's.</summary>
public class AccountsPaymentListItemDto
{
    public Guid Id { get; set; }

    /// <summary>AccountsEntryKinds — JobAdPayment, CommercialAdPayment or Refund.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>"Job" or "Commercial" — which kind of ad the money belongs to.</summary>
    public string AdKind { get; set; } = string.Empty;
    public string AdTitle { get; set; } = string.Empty;

    /// <summary>The employer or advertiser who paid / got the refund.</summary>
    public string EmployerDisplayName { get; set; } = string.Empty;

    /// <summary>Positive for money in, negative for a refund.</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>When the payment was confirmed / the refund was made.</summary>
    public DateTime? PaidAt { get; set; }

    /// <summary>Who confirmed the payment or made the refund — the logged-in staff member.</summary>
    public string RecordedByName { get; set; } = string.Empty;

    /// <summary>Authenticated API path to the payment receipt / refund transfer image.</summary>
    public string ReceiptUrl { get; set; } = string.Empty;

    /// <summary>Refunds entered as a percentage.</summary>
    public decimal? RefundPercent { get; set; }

    /// <summary>CvTopUp rows bought as extra CVs: how many (an upgrade shows PackageName instead).</summary>
    public int? ExtraCvCount { get; set; }

    /// <summary>Confirmed 2026-12-03 (product owner): marks a payment made at a price that's no
    /// longer the package's current one ("سعر قديم"), with the current price for comparison.</summary>
    public bool IsOldPrice { get; set; }
    public decimal? CurrentPackagePrice { get; set; }
    public string? PackageName { get; set; }
}

public class AccountsMonthSummaryDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public int? Day { get; set; }

    /// <summary>All payments confirmed in the period.</summary>
    public decimal TotalIn { get; set; }

    /// <summary>All refunds made in the period (a positive number).</summary>
    public decimal TotalRefunded { get; set; }

    /// <summary>TotalIn − TotalRefunded.</summary>
    public decimal TotalAmount { get; set; }

    public string Currency { get; set; } = "EGP";
    public int PaymentsCount { get; set; }
    public int RefundsCount { get; set; }
}

public class AccountsReceiptFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

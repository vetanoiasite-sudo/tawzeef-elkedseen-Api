using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.Employers;

public class EmployerDocumentDto
{
    public Guid Id { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ReviewStatus { get; set; } = string.Empty;
    public string? RejectionReason { get; set; }
    public DateTime UploadedAt { get; set; }
}

/// <summary>Mirrors JobSeekers/JobSeekerProfileDtos.cs's JobSeekerDocumentFileDto — same "stream
/// straight through IFileStorage, no signed URL" pattern (RBAC_PERMISSIONS.md §4.4/§5).</summary>
/// <summary>The home page's "cooperating companies" showcase, and its "view all" list — Approved
/// + Active cooperation with at least one office (2026-11-25 product decision, replaces the home
/// page's governorates section). Never contact info, same rule as every other public employer
/// surface.</summary>
public class PublicEmployerListItemDto
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? LogoUrl { get; set; }
}

public class PublicEmployerQueryDto
{
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

/// <summary>The "open this company's profile" public page — same fields as the list item plus
/// BusinessActivity (a harmless "about the company" line). Deliberately never CompanyEmail,
/// CompanyPhone, RepresentativeName/Role, or any verification document — confirmed 2026-11-25:
/// an anonymous visitor sees enough to recognize/trust the brand, nothing an office hasn't
/// already vetted for contact purposes.</summary>
public class PublicEmployerDetailDto
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? BusinessActivity { get; set; }
    public string? LogoUrl { get; set; }
}

public class EmployerDocumentFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

public class EmployerProfileDto
{
    /// <summary>2026-12-16: required company fields still empty (EmployerRequiredFields).</summary>
    public List<string> MissingRequiredFields { get; set; } = [];

    public Guid Id { get; set; }

    public string LegalName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? BusinessActivity { get; set; }
    public string? Address { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? CompanyEmail { get; set; }
    public string? CompanyPhone { get; set; }
    public string? RepresentativeName { get; set; }
    public string? RepresentativeRole { get; set; }
    /// <summary>2026-12-15 (E2E): the mobile typed at sign-up (the account's PhoneNumber) — set only
    /// on the office's company page, which otherwise showed no way to reach the representative.</summary>
    public string? RepresentativeMobile { get; set; }

    /// <summary>Pharmacy / Shop / Other (2026-12-03) — decides RequiredDocumentTypes.</summary>
    public string BusinessType { get; set; } = string.Empty;
    public string? Website { get; set; }
    public string? HiringContactName { get; set; }
    public string? HiringContactPhone { get; set; }
    public string? HiringContactEmail { get; set; }

    /// <summary>Server-driven list of the documents this employer must have, for its business
    /// type — the frontend renders upload slots / missing-document hints from this, never its own copy.</summary>
    public List<string> RequiredDocumentTypes { get; set; } = [];

    /// <summary>A relative API path (e.g. /api/employers/{id}/logo), never the raw storage key —
    /// null when no logo has been uploaded yet. The endpoint it points to is [AllowAnonymous].</summary>
    public string? LogoUrl { get; set; }

    /// <summary>Same idea as JobSeekerProfileDto.ValidComplaintCount — always 0 on the self-service
    /// GET /api/employers/me response, which reuses this same DTO.</summary>
    public int ValidComplaintCount { get; set; }

    /// <summary>Populated only when a specific office is reviewing this employer
    /// (EmployerReviewService.GetByIdAsync) — that office's own status. Null on the self-service
    /// GET /api/employers/me response, which reuses this same DTO; the employer's own statuses
    /// across every office are GET /api/employers/me/offices instead (EmployerOfficeStatusDto).</summary>
    public EmployerOfficeStatusDto? OfficeApplication { get; set; }

    public List<EmployerDocumentDto> Documents { get; set; } = [];
}

/// <summary>Only the "complete company profile" fields — LegalName/DisplayName come from
/// registration and change there, not here (same exclusion rule as JobSeeker's FullName/MobileNumber).</summary>
public class UpdateEmployerProfileDto
{
    [MaxLength(200, ErrorMessage = "النشاط التجاري طويل أكتر من اللازم.")]
    public string? BusinessActivity { get; set; }

    [MaxLength(300, ErrorMessage = "العنوان طويل أكتر من اللازم.")]
    public string? Address { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المحافظة طويل أكتر من اللازم.")]
    public string? Governorate { get; set; }

    [MaxLength(100, ErrorMessage = "اسم المدينة طويل أكتر من اللازم.")]
    public string? City { get; set; }

    [MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string? CompanyEmail { get; set; }

    [MaxLength(30, ErrorMessage = "رقم التليفون طويل أكتر من اللازم.")]
    public string? CompanyPhone { get; set; }

    [MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string? RepresentativeName { get; set; }

    [MaxLength(100, ErrorMessage = "المنصب الوظيفي طويل أكتر من اللازم.")]
    public string? RepresentativeRole { get; set; }

    /// <summary>Null keeps the current type (2026-12-03).</summary>
    public Tawzeef.Domain.Enums.EmployerBusinessType? BusinessType { get; set; }

    [MaxLength(300, ErrorMessage = "لينك الموقع طويل أكتر من اللازم.")]
    public string? Website { get; set; }

    [MaxLength(200, ErrorMessage = "اسم مسئول التوظيف طويل أكتر من اللازم.")]
    public string? HiringContactName { get; set; }

    [MaxLength(30, ErrorMessage = "رقم مسئول التوظيف طويل أكتر من اللازم.")]
    public string? HiringContactPhone { get; set; }

    [MaxLength(200, ErrorMessage = "إيميل مسئول التوظيف طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "إيميل مسئول التوظيف مش صحيح.")]
    public string? HiringContactEmail { get; set; }
}

using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.OfficeUsers;

/// <summary>API_DOCUMENTATION.md §3.3. OfficeId is only read for a SuperAdmin caller — an
/// office member always invites into their own office regardless of what's sent here.</summary>
public class InviteOfficeStaffDto
{
    [Required(ErrorMessage = "الاسم الكامل مطلوب."), MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string FullName { get; set; } = string.Empty;

    /// <summary>The invite's one and only identifier — OfficeUserService.InviteAsync emails a
    /// one-time accept link here.</summary>
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    /// <summary>OfficeAdmin (مدير الخدمة) or OfficeStaff — the old Viewer/FinanceAccounts/
    /// RecruitmentOfficer values are rejected (replaced by TemplateCodes, 2026-12-08).</summary>
    [Required(ErrorMessage = "لازم تحدد الدور.")]
    public OfficeRole Role { get; set; }

    /// <summary>OfficeRoleTemplates codes — OfficeStaff only.</summary>
    public List<string> TemplateCodes { get; set; } = [];

    /// <summary>Individual extra permissions on top of the templates — OfficeStaff only.</summary>
    public List<string> PermissionCodes { get; set; } = [];

    public Guid? OfficeId { get; set; }
}

public class UpdateOfficeUserPermissionsDto
{
    public List<string> TemplateCodes { get; set; } = [];
    public List<string> PermissionCodes { get; set; } = [];
}

/// <summary>2026-12-15 (product owner): an invite that wasn't accepted yet — shown on the staff
/// page under "دعوات مستنية" with resend/cancel.</summary>
public class OfficeStaffInviteDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public List<string> TemplateNames { get; set; } = [];
    public DateTime SentAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool IsExpired { get; set; }

    /// <summary>Whether the caller may resend or cancel it (same rules as sending it).</summary>
    public bool CanManage { get; set; }
}

public class OfficeUserDto
{
    public Guid MembershipId { get; set; }
    public Guid UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string MembershipStatus { get; set; } = string.Empty;
    public List<string> TemplateCodes { get; set; } = [];

    /// <summary>The individual extras only (StaffPermissionGrant rows).</summary>
    public List<string> PermissionCodes { get; set; } = [];

    /// <summary>Templates + extras + universal — what this person can actually do.</summary>
    public List<string> EffectivePermissionCodes { get; set; } = [];

    /// <summary>Whether the caller may change this member's permissions or deactivate them.</summary>
    public bool CanManage { get; set; }
}

public class OfficeRoleTemplateDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Duties { get; set; } = string.Empty;
    public List<string> PermissionCodes { get; set; } = [];
}

public class OfficePermissionLabelDto
{
    public string Code { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public class OfficePermissionCatalogueDto
{
    public List<OfficeRoleTemplateDto> Templates { get; set; } = [];
    public List<OfficePermissionLabelDto> Permissions { get; set; } = [];

    /// <summary>Templates a non-OfficeAdmin (مسئول الصلاحيات) may not hand out.</summary>
    public List<string> ManagerOnlyTemplateCodes { get; set; } = [];

    /// <summary>Permission codes a non-OfficeAdmin may not hand out as extras.</summary>
    public List<string> ManagerOnlyPermissionCodes { get; set; } = [];
}

public class MyOfficePermissionsDto
{
    public string Role { get; set; } = string.Empty;
    public bool IsFullAccess { get; set; }
    public List<OfficeRoleTemplateDto> Templates { get; set; } = [];

    /// <summary>Every permission the caller holds, with Arabic labels, in catalogue order.</summary>
    public List<OfficePermissionLabelDto> Permissions { get; set; } = [];

    /// <summary>Every code the caller holds right now (same as login's permissionCodes) — the
    /// frontend refreshes its session with it, so a permission change applies without signing out.</summary>
    public List<string> PermissionCodes { get; set; } = [];
}

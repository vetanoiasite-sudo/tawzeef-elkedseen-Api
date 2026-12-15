using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.EmployerStaff;

public class InviteEmployerStaffDto
{
    [Required(ErrorMessage = "الاسم الكامل مطلوب."), MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;
}

public class AcceptEmployerInviteDto
{
    [Required(ErrorMessage = "لينك الدعوة ناقص.")]
    public string InviteToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string Password { get; set; } = string.Empty;
}

public class EmployerStaffMemberDto
{
    /// <summary>EmployerMember.Id for a member, EmployerStaffInvite.Id for a pending invite.</summary>
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>"Active" | "Revoked" | "Invited".</summary>
    public string Status { get; set; } = string.Empty;
    public DateTime? JoinedAt { get; set; }
    public DateTime? InviteExpiresAt { get; set; }
}

public class EmployerStaffListDto
{
    public List<EmployerStaffMemberDto> Members { get; set; } = [];
    public int MaxStaff { get; set; }

    /// <summary>Active members + pending invites — counts toward MaxStaff.</summary>
    public int UsedSeats { get; set; }

    /// <summary>Invites need the company approved (and cooperating) at an office at least once.</summary>
    public bool CanInvite { get; set; }
    public string? CannotInviteReason { get; set; }
}

public class EmployerActivityDto
{
    public string Action { get; set; } = string.Empty;
    public string? ByName { get; set; }
    public bool ByOwner { get; set; }
    public string? RelatedType { get; set; }
    public Guid? RelatedId { get; set; }
    public DateTime At { get; set; }
}

/// <summary>What a company staff member may see of the company — name and logo only.</summary>
public class EmployerCardDto
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public bool IsOwner { get; set; }
}

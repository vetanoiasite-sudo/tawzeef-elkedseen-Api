using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Auth;

public class RequestOtpDto
{
    [Required(ErrorMessage = "رقم الهاتف مطلوب."), MaxLength(30, ErrorMessage = "رقم الهاتف طويل أكتر من اللازم.")]
    public string PhoneNumber { get; set; } = string.Empty;

    public OtpPurpose Purpose { get; set; } = OtpPurpose.Registration;
}

public class VerifyOtpDto
{
    [Required(ErrorMessage = "رقم الهاتف مطلوب."), MaxLength(30, ErrorMessage = "رقم الهاتف طويل أكتر من اللازم.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "كود التحقق مطلوب."), MaxLength(10, ErrorMessage = "كود التحقق طويل أكتر من اللازم.")]
    public string Code { get; set; } = string.Empty;

    public OtpPurpose Purpose { get; set; } = OtpPurpose.Registration;
}

public class OtpVerifiedDto
{
    public string OtpToken { get; set; } = string.Empty;
}

/// <summary>Email OTP, added 2026-11-23 — registration now requires the email to be verified
/// before the account is created (RegisterJobSeekerDto.OtpToken's doc comment).</summary>
public class RequestEmailOtpDto
{
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    public OtpPurpose Purpose { get; set; } = OtpPurpose.Registration;
}

public class VerifyEmailOtpDto
{
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "كود التحقق مطلوب."), MaxLength(10, ErrorMessage = "كود التحقق طويل أكتر من اللازم.")]
    public string Code { get; set; } = string.Empty;

    public OtpPurpose Purpose { get; set; } = OtpPurpose.Registration;
}

/// <summary>Confirmed 2026-12-02: lets the registration wizard check phone/email/national-ID
/// uniqueness per step (e.g. right after PersonalDataStep, before advancing to the next step)
/// instead of only at the final RegisterXAsync call — same checks as those methods already run,
/// just without creating anything. Every field is optional; only the ones provided are checked.</summary>
public class CheckRegistrationAvailabilityDto
{
    [MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم.")]
    public string? Email { get; set; }

    [MaxLength(30, ErrorMessage = "رقم الهاتف طويل أكتر من اللازم.")]
    public string? MobileNumber { get; set; }

    [MaxLength(20, ErrorMessage = "الرقم القومي طويل أكتر من اللازم.")]
    public string? NationalId { get; set; }
}

public class RegistrationAvailabilityDto
{
    public bool EmailTaken { get; set; }
    public bool MobileNumberTaken { get; set; }
    public bool NationalIdTaken { get; set; }
}

/// <summary>Final step of the forgot-password flow — the caller already has a VerifiedToken from
/// POST /api/auth/otp/email/verify (called with Purpose: "PasswordReset"; request/verify reuse
/// the existing email-OTP endpoints as-is, no dedicated "forgot password" endpoint needed for
/// those two steps). This endpoint is the only new one: it consumes that token and sets the new
/// password, same RemovePasswordAsync+AddPasswordAsync mechanism as the CLI reset-password
/// bootstrap tool (Program.cs) — AddIdentityCore has no token provider registered, so
/// UserManager's own GeneratePasswordResetTokenAsync/ResetPasswordAsync aren't available.</summary>
public class ResetPasswordDto
{
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "كود تأكيد الإيميل ناقص.")]
    public string OtpToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور الجديدة مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string NewPassword { get; set; } = string.Empty;
}

public class RegisterJobSeekerDto
{
    [Required(ErrorMessage = "الاسم الكامل مطلوب."), MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string FullName { get; set; } = string.Empty;

    /// <summary>Egyptian national ID — exactly 14 digits, unique per job seeker (added 2026-11-23
    /// on explicit product request: a job seeker must not be able to register with the same name
    /// as another's company/identity with nothing distinguishing the two records).</summary>
    [Required(ErrorMessage = "الرقم القومي مطلوب."), RegularExpression(@"^\d{14}$", ErrorMessage = "الرقم القومي لازم يكون 14 رقم بالظبط.")]
    public string NationalId { get; set; } = string.Empty;

    [Required(ErrorMessage = "رقم الموبايل مطلوب."), MaxLength(30, ErrorMessage = "رقم الموبايل طويل أكتر من اللازم.")]
    public string MobileNumber { get; set; } = string.Empty;

    /// <summary>Login is by email for every account now (temporary product decision — see
    /// LoginDto's doc comment). MobileNumber is still collected but never phone-verified.</summary>
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    /// <summary>The opaque token VerifyEmailOtpAsync returned for this same Email — proves the
    /// email was actually verified before the account gets created (added 2026-11-23).</summary>
    [Required(ErrorMessage = "كود تأكيد الإيميل ناقص.")]
    public string OtpToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string Password { get; set; } = string.Empty;

    /// <summary>Must be true — enforced in AuthService.RegisterJobSeekerAsync, not by a data
    /// annotation ([Required] on bool never rejects the default `false`). Added 2026-12-01:
    /// registration now gates on explicit terms/privacy-policy acceptance, like every other site.</summary>
    public bool AcceptTerms { get; set; }
}

public class RegisterEmployerDto
{
    [Required(ErrorMessage = "اسم ممثل الشركة مطلوب."), MaxLength(200, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string RepresentativeName { get; set; } = string.Empty;

    [Required(ErrorMessage = "رقم الموبايل مطلوب."), MaxLength(30, ErrorMessage = "رقم الموبايل طويل أكتر من اللازم.")]
    public string MobileNumber { get; set; } = string.Empty;

    /// <summary>Required — same reasoning as RegisterJobSeekerDto.Email.</summary>
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    /// <summary>Same as RegisterJobSeekerDto.OtpToken — proves this Email was verified.</summary>
    [Required(ErrorMessage = "كود تأكيد الإيميل ناقص.")]
    public string OtpToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "الاسم القانوني للشركة مطلوب."), MaxLength(250, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string LegalName { get; set; } = string.Empty;

    [Required(ErrorMessage = "اسم الشركة مطلوب."), MaxLength(250, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Confirmed 2026-12-03 (product owner): Pharmacy / Shop / Other — decides the extra
    /// required documents (EmployerRequiredDocuments).</summary>
    [Required(ErrorMessage = "اختار نوع النشاط.")]
    public EmployerBusinessType? BusinessType { get; set; }

    /// <summary>Optional website or social page.</summary>
    [MaxLength(300, ErrorMessage = "لينك الموقع طويل أكتر من اللازم.")]
    public string? Website { get; set; }

    // Confirmed 2026-12-16 (product owner): required at sign-up (EmployerRequiredFields).
    [Required(ErrorMessage = "اختار المحافظة."), MaxLength(100, ErrorMessage = "اسم المحافظة طويل أكتر من اللازم.")]
    public string Governorate { get; set; } = string.Empty;

    [Required(ErrorMessage = "اختار المدينة."), MaxLength(100, ErrorMessage = "اسم المدينة طويل أكتر من اللازم.")]
    public string City { get; set; } = string.Empty;

    [Required(ErrorMessage = "عنوان الشركة مطلوب."), MaxLength(300, ErrorMessage = "العنوان طويل أكتر من اللازم.")]
    public string Address { get; set; } = string.Empty;

    [Required(ErrorMessage = "نشاط الشركة مطلوب."), MaxLength(200, ErrorMessage = "نشاط الشركة طويل أكتر من اللازم.")]
    public string BusinessActivity { get; set; } = string.Empty;

    /// <summary>The recruitment officer — name + phone required, email optional (2026-12-03).</summary>
    [Required(ErrorMessage = "اسم مسئول التوظيف مطلوب."), MaxLength(200, ErrorMessage = "اسم مسئول التوظيف طويل أكتر من اللازم.")]
    public string HiringContactName { get; set; } = string.Empty;

    [Required(ErrorMessage = "رقم مسئول التوظيف مطلوب."), MaxLength(30, ErrorMessage = "رقم مسئول التوظيف طويل أكتر من اللازم.")]
    public string HiringContactPhone { get; set; } = string.Empty;

    [MaxLength(200, ErrorMessage = "إيميل مسئول التوظيف طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "إيميل مسئول التوظيف مش صحيح.")]
    public string? HiringContactEmail { get; set; }

    /// <summary>Same as RegisterJobSeekerDto.AcceptTerms.</summary>
    public bool AcceptTerms { get; set; }
}

/// <summary>Confirmed 2026-11-29, revised same day: email + password only, no phone number
/// collected anywhere in this flow — InviteToken (from the emailed accept link) identifies which
/// invite this is, and the invitee sets their own Password here, which the inviting
/// OfficeAdmin/SuperAdmin never sees (OfficeStaffInvite doc comment). AuthService.AcceptStaffInviteAsync
/// uses the invite's own Email as both ApplicationUser.Email and UserName (PhoneNumber stays null
/// — IdentityUser.PhoneNumber is nullable, login was already by email for every account type).</summary>
public class AcceptOfficeInviteDto
{
    [Required(ErrorMessage = "لينك الدعوة ناقص.")]
    public string InviteToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>peppy-greeting-lighthouse.md's plan — a brand-new "Advertiser" account type, simpler
/// than RegisterEmployerDto (no LegalName — DisplayName is the only company-facing name an
/// advertiser needs). Mirrors it otherwise: email OTP required, picks office(s) at registration.
/// Unlike Employer, the AdvertiserOfficeApplication rows this creates are auto-approved (no
/// document/KYC review step exists for this account type — Advertiser.cs's doc comment).</summary>
public class RegisterAdvertiserDto
{
    [Required(ErrorMessage = "اسم الجهة المعلنة مطلوب."), MaxLength(250, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(200, ErrorMessage = "اسم المسؤول طويل أكتر من اللازم.")]
    public string? RepresentativeName { get; set; }

    [Required(ErrorMessage = "رقم الموبايل مطلوب."), MaxLength(30, ErrorMessage = "رقم الموبايل طويل أكتر من اللازم.")]
    public string MobileNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "البريد الإلكتروني مطلوب."), MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده مش صحيح.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "كود تأكيد الإيميل ناقص.")]
    public string OtpToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة."), MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف/أرقام على الأقل.")]
    public string Password { get; set; } = string.Empty;

    /// <summary>Same as RegisterJobSeekerDto.AcceptTerms.</summary>
    public bool AcceptTerms { get; set; }
}

/// <summary>Identifier is always an email, for every account type (JobSeeker, Employer,
/// OfficeAdmin, OfficeStaff, SuperAdmin) — temporary product decision, 2026-11-23, confirmed again
/// 2026-11-23: phone-number login is deliberately not supported, even as a fallback, until OTP
/// phone verification comes back. Every account creation path requires an email (registration,
/// office-staff invite, seed-superadmin) specifically so this holds with no exceptions.</summary>
public class LoginDto
{
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب.")]
    public string Identifier { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة.")]
    public string Password { get; set; } = string.Empty;
}

public class AuthResultDto
{
    public Guid UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public Guid? JobSeekerProfileId { get; set; }
    public Guid? EmployerId { get; set; }

    /// <summary>2026-12-08: false for a company staff member (role "Employer" too) — the frontend
    /// hides the company profile/documents and staff screens for them.</summary>
    public bool IsEmployerOwner { get; set; }

    public Guid? AdvertiserId { get; set; }

    /// <summary>"SuperAdmin" | "OfficeAdmin" | "OfficeStaff" | "JobSeeker" | "Employer" | "Advertiser" — API_DOCUMENTATION.md §3.1,
    /// what the frontend router uses to pick a landing page.</summary>
    public string Role { get; set; } = string.Empty;
    public Guid? OfficeId { get; set; }

    /// <summary>What useAccess().hasPermission() gates the office-staff UI on
    /// (PROJECT_ARCHITECTURE_FRONTEND.md §13.3) — empty for SuperAdmin/JobSeeker/Employer, who are
    /// each covered by their own shortcut on the frontend instead (RBAC_PERMISSIONS.md §2/§3).</summary>
    public List<string> PermissionCodes { get; set; } = [];

    public string AccessToken { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

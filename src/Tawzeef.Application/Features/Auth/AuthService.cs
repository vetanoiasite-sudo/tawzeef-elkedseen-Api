using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.Auth;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Auth;

public class AuthService(
    IUnitOfWork uow,
    UserManager<ApplicationUser> userManager,
    IOtpSender otpSender,
    IEmailSender emailSender,
    IJwtTokenGenerator tokenGenerator) : IAuthService
{
    private const int OtpLifetimeMinutes = 5;
    private const int OtpTokenLifetimeMinutes = 15;
    /// <summary>2026-12-15 (UX review, product owner): the sign-up wizard now resumes where it
    /// left off for up to 24 hours (browser-side draft), and the job seeker's 6 steps alone often
    /// took longer than 15 minutes — the last step then failed with "confirm your email first" and
    /// there was no way back. The verified-email token for REGISTRATION lasts as long as the draft;
    /// it is still single-use and tied to the one email (ConsumeEmailOtpTokenAsync). Other
    /// purposes (password reset) keep the short lifetime.</summary>
    private const int RegistrationOtpTokenLifetimeMinutes = 24 * 60;
    private const byte MaxOtpAttempts = 5;

    public async Task<ServiceResult> RequestOtpAsync(RequestOtpDto dto, CancellationToken ct = default)
    {
        var phoneNumber = EgyptianMobile.Normalize(dto.PhoneNumber) ?? dto.PhoneNumber.Trim();
        var throttle = await CheckOtpThrottleAsync(o => o.PhoneNumber == phoneNumber, ct);
        if (throttle is not null) return ServiceResult.Invalid(throttle);
        var code = GenerateNumericCode(6);

        await uow.Repository<OtpVerification>().AddAsync(new OtpVerification
        {
            Id = Guid.NewGuid(),
            PhoneNumber = phoneNumber,
            CodeHash = Hash(code),
            Purpose = dto.Purpose,
            ExpiresAt = DateTime.UtcNow.AddMinutes(OtpLifetimeMinutes),
        }, ct);
        await uow.SaveChangesAsync(ct);

        await otpSender.SendAsync(phoneNumber, code, ct);
        return ServiceResult.Success();
    }

    /// <summary>Confirmed 2026-12-03: each new code came with 5 fresh guesses and nothing limited
    /// how many codes one address could request — so a reset code could be brute-forced by asking
    /// again, and anyone could flood someone else's inbox/phone. Per address: one code a minute, at
    /// most 5 an hour (per-IP limits sit in front of this in AuthController). OtpVerification has no
    /// creation stamp, so "created at" is ExpiresAt minus the fixed lifetime.</summary>
    private async Task<string?> CheckOtpThrottleAsync(
        System.Linq.Expressions.Expression<Func<OtpVerification, bool>> sameAddress, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var lifetime = TimeSpan.FromMinutes(OtpLifetimeMinutes);
        var recent = await uow.Repository<OtpVerification>().ListAsync(sameAddress, ct: ct);
        var createdTimes = recent.Select(o => o.ExpiresAt - lifetime).Where(t => t > now.AddHours(-1)).ToList();

        if (createdTimes.Any(t => t > now.AddMinutes(-1)))
            return "استنى دقيقة قبل ما تطلب رمز جديد.";
        if (createdTimes.Count >= 5)
            return "طلبت رموز كتير الساعة دي — استنى شوية وجرّب تاني.";
        return null;
    }

    public async Task<ServiceResult<OtpVerifiedDto>> VerifyOtpAsync(VerifyOtpDto dto, CancellationToken ct = default)
    {
        var phoneNumber = EgyptianMobile.Normalize(dto.PhoneNumber) ?? dto.PhoneNumber.Trim();
        var candidates = await uow.Repository<OtpVerification>().ListAsync(
            o => o.PhoneNumber == phoneNumber && o.Purpose == dto.Purpose && o.ConsumedAt == null && o.ExpiresAt > DateTime.UtcNow,
            ct: ct);
        var otp = candidates.OrderByDescending(o => o.ExpiresAt).FirstOrDefault();

        if (otp is null) return ServiceResult<OtpVerifiedDto>.Invalid("مفيش رمز شغال للرقم ده — اطلب رمز جديد.");
        if (otp.AttemptCount >= MaxOtpAttempts) return ServiceResult<OtpVerifiedDto>.Invalid("حاولت كتير أوي — اطلب رمز جديد.");

        if (otp.CodeHash != Hash(dto.Code.Trim()))
        {
            otp.AttemptCount++;
            uow.Repository<OtpVerification>().Update(otp);
            await uow.SaveChangesAsync(ct);
            return ServiceResult<OtpVerifiedDto>.Invalid("الرمز مش صحيح.");
        }

        otp.ConsumedAt = DateTime.UtcNow;
        otp.VerifiedToken = GenerateOpaqueToken();
        otp.VerifiedTokenExpiresAt = DateTime.UtcNow.AddMinutes(OtpTokenLifetimeMinutes);
        uow.Repository<OtpVerification>().Update(otp);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<OtpVerifiedDto>.Success(new OtpVerifiedDto { OtpToken = otp.VerifiedToken });
    }

    /// <summary>Same flow as RequestOtpAsync, over email instead of SMS — added 2026-11-23 so
    /// registration can require a verified email (RegisterJobSeekerDto.OtpToken's doc comment).</summary>
    public async Task<ServiceResult> RequestEmailOtpAsync(RequestEmailOtpDto dto, CancellationToken ct = default)
    {
        var email = dto.Email.Trim();
        var throttle = await CheckOtpThrottleAsync(o => o.Email == email, ct);
        if (throttle is not null) return ServiceResult.Invalid(throttle);
        var code = GenerateNumericCode(6);

        await uow.Repository<OtpVerification>().AddAsync(new OtpVerification
        {
            Id = Guid.NewGuid(),
            Email = email,
            CodeHash = Hash(code),
            Purpose = dto.Purpose,
            ExpiresAt = DateTime.UtcNow.AddMinutes(OtpLifetimeMinutes),
        }, ct);
        await uow.SaveChangesAsync(ct);

        await emailSender.SendAsync(email, "رمز تأكيد البريد الإلكتروني", $"رمز التأكيد بتاعك: {code}");
        return ServiceResult.Success();
    }

    /// <summary>Same flow as VerifyOtpAsync, over email — see RequestEmailOtpAsync's doc comment.</summary>
    public async Task<ServiceResult<OtpVerifiedDto>> VerifyEmailOtpAsync(VerifyEmailOtpDto dto, CancellationToken ct = default)
    {
        var email = dto.Email.Trim();
        var candidates = await uow.Repository<OtpVerification>().ListAsync(
            o => o.Email == email && o.Purpose == dto.Purpose && o.ConsumedAt == null && o.ExpiresAt > DateTime.UtcNow,
            ct: ct);
        var otp = candidates.OrderByDescending(o => o.ExpiresAt).FirstOrDefault();

        if (otp is null) return ServiceResult<OtpVerifiedDto>.Invalid("مفيش رمز شغال للبريد الإلكتروني ده — اطلب رمز جديد.");
        if (otp.AttemptCount >= MaxOtpAttempts) return ServiceResult<OtpVerifiedDto>.Invalid("حاولت كتير أوي — اطلب رمز جديد.");

        if (otp.CodeHash != Hash(dto.Code.Trim()))
        {
            otp.AttemptCount++;
            uow.Repository<OtpVerification>().Update(otp);
            await uow.SaveChangesAsync(ct);
            return ServiceResult<OtpVerifiedDto>.Invalid("الرمز مش صحيح.");
        }

        otp.ConsumedAt = DateTime.UtcNow;
        otp.VerifiedToken = GenerateOpaqueToken();
        otp.VerifiedTokenExpiresAt = DateTime.UtcNow.AddMinutes(
            dto.Purpose == OtpPurpose.Registration ? RegistrationOtpTokenLifetimeMinutes : OtpTokenLifetimeMinutes);
        uow.Repository<OtpVerification>().Update(otp);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<OtpVerifiedDto>.Success(new OtpVerifiedDto { OtpToken = otp.VerifiedToken });
    }

    /// <summary>Confirmed 2026-12-02: same uniqueness checks RegisterJobSeekerAsync/
    /// RegisterEmployerAsync/RegisterAdvertiserAsync already run on these fields, exposed
    /// standalone so the registration wizard can validate per step (e.g. right after
    /// PersonalDataStep) instead of only finding out at the very last step's submit — never
    /// creates anything.</summary>
    public async Task<ServiceResult<RegistrationAvailabilityDto>> CheckRegistrationAvailabilityAsync(CheckRegistrationAvailabilityDto dto, CancellationToken ct = default)
    {
        var result = new RegistrationAvailabilityDto();

        if (!string.IsNullOrWhiteSpace(dto.Email))
        {
            var email = dto.Email.Trim();
            result.EmailTaken = await userManager.FindByEmailAsync(email) is not null;
        }

        if (!string.IsNullOrWhiteSpace(dto.MobileNumber))
        {
            // 2026-12-15: compared in the one stored form, so "+2010…" finds "010…".
            var phoneNumber = EgyptianMobile.Normalize(dto.MobileNumber) ?? dto.MobileNumber.Trim();
            result.MobileNumberTaken = await userManager.FindByNameAsync(phoneNumber) is not null;
        }

        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var nationalId = dto.NationalId.Trim();
            result.NationalIdTaken = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.NationalId == nationalId, ct: ct) is not null;
        }

        return ServiceResult<RegistrationAvailabilityDto>.Success(result);
    }

    /// <summary>The forgot-password flow's last step — ResetPasswordDto's doc comment explains why
    /// request/verify reuse the existing email-OTP endpoints and only this step is new.</summary>
    public async Task<ServiceResult> ResetPasswordAsync(ResetPasswordDto dto, CancellationToken ct = default)
    {
        var email = dto.Email.Trim();

        var otp = await uow.Repository<OtpVerification>().FindAsync(
            o => o.Email == email
                && o.Purpose == OtpPurpose.PasswordReset
                && o.VerifiedToken == dto.OtpToken.Trim()
                && o.VerifiedTokenUsedAt == null
                && o.VerifiedTokenExpiresAt > DateTime.UtcNow,
            ct: ct);
        if (otp is null) return ServiceResult.Invalid("لازم تأكّد البريد الإلكتروني الأول.");

        var user = await userManager.FindByEmailAsync(email);
        if (user is null) return ServiceResult.NotFound("مفيش حساب بالبريد الإلكتروني ده.");

        // 2026-12-16: check the new password against every rule first. RemovePasswordAsync saves
        // straight away, so a weak password used to leave the account with no password at all —
        // the old one gone and the new one refused.
        var passwordErrors = await PasswordErrorsAsync(user, dto.NewPassword);
        if (passwordErrors.Count > 0) return ServiceResult.Invalid(passwordErrors);

        // Not GeneratePasswordResetTokenAsync/ResetPasswordAsync — see ResetPasswordDto's doc
        // comment. RemovePasswordAsync + AddPasswordAsync needs no token provider.
        var removeResult = await userManager.RemovePasswordAsync(user);
        if (!removeResult.Succeeded)
            return ServiceResult.Invalid(removeResult.Errors.Select(e => e.Description));

        var addResult = await userManager.AddPasswordAsync(user, dto.NewPassword);
        if (!addResult.Succeeded)
            return ServiceResult.Invalid(addResult.Errors.Select(e => e.Description));

        // Confirmed 2026-12-03: a reset must sign out every existing session (e.g. whoever knew the
        // old password) — rotating the stamp invalidates all earlier tokens (ActiveAccountTokenCheck).
        // Also lifts any lockout, since the owner just proved control of the email.
        await userManager.UpdateSecurityStampAsync(user);
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);

        otp.VerifiedTokenUsedAt = DateTime.UtcNow;
        uow.Repository<OtpVerification>().Update(otp);
        await uow.SaveChangesAsync(ct);

        return ServiceResult.Success();
    }

    /// <summary>Every password rule the new password breaks (Identity's validators, Arabic messages
    /// from ArabicIdentityErrorDescriber) — empty when it's fine.</summary>
    private async Task<List<string>> PasswordErrorsAsync(ApplicationUser user, string password)
    {
        var errors = new List<string>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(userManager, user, password);
            if (!check.Succeeded) errors.AddRange(check.Errors.Select(e => e.Description));
        }
        return errors;
    }

    /// <summary>Consumes the opaque token from VerifyEmailOtpAsync — RegisterJobSeekerAsync/
    /// RegisterEmployerAsync both call this before creating the account, so an account can't be
    /// created without first proving the email was actually verified for this same email and
    /// Purpose.Registration.</summary>
    private async Task<string?> ConsumeEmailOtpTokenAsync(string email, string otpToken, CancellationToken ct)
    {
        var otp = await uow.Repository<OtpVerification>().FindAsync(
            o => o.Email == email
                && o.Purpose == OtpPurpose.Registration
                && o.VerifiedToken == otpToken
                && o.VerifiedTokenUsedAt == null
                && o.VerifiedTokenExpiresAt > DateTime.UtcNow,
            ct: ct);
        if (otp is null) return "لازم تأكّد البريد الإلكتروني الأول.";

        otp.VerifiedTokenUsedAt = DateTime.UtcNow;
        uow.Repository<OtpVerification>().Update(otp);
        return null;
    }

    public async Task<ServiceResult<AuthResultDto>> RegisterJobSeekerAsync(RegisterJobSeekerDto dto, CancellationToken ct = default)
    {
        // 2026-12-15: Egyptian mobile only, stored as "01XXXXXXXXX" (EgyptianMobile).
        var phoneNumber = EgyptianMobile.Normalize(dto.MobileNumber);
        if (phoneNumber is null) return ServiceResult<AuthResultDto>.Invalid(EgyptianMobile.InvalidMessage);

        // No phone OTP step — removed 2026-11-23 (LoginDto's doc comment). Email OTP is required
        // instead, added the same day — ConsumeEmailOtpTokenAsync's doc comment. El-Kedseen
        // (2026-12-10): one office only, so the job seeker is attached to it automatically
        // (TheOffice) — nothing to pick.
        var theOffice = await TheOffice.GetAsync(uow, ct);
        if (theOffice is null) return ServiceResult<AuthResultDto>.Invalid(TheOffice.UnavailableMessage);
        EmploymentOffice[] offices = [theOffice];

        // [Required] on a bool never rejects false, so this is checked here instead — added
        // 2026-12-01: registration now gates on explicit terms/privacy-policy acceptance.
        if (!dto.AcceptTerms)
            return ServiceResult<AuthResultDto>.Invalid("لازم توافق على الشروط والأحكام وسياسة الخصوصية.");

        if (await userManager.FindByNameAsync(phoneNumber) is not null)
            return ServiceResult<AuthResultDto>.Conflict("رقم الهاتف ده متسجل قبل كده.");

        var email = dto.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            return ServiceResult<AuthResultDto>.Conflict("البريد الإلكتروني ده متسجل قبل كده.");

        var otpError = await ConsumeEmailOtpTokenAsync(email, dto.OtpToken.Trim(), ct);
        if (otpError is not null) return ServiceResult<AuthResultDto>.Invalid(otpError);

        var nationalId = dto.NationalId.Trim();
        if (await uow.Repository<JobSeekerProfile>().FindAsync(p => p.NationalId == nationalId, ct: ct) is not null)
            return ServiceResult<AuthResultDto>.Conflict("الرقم القومي ده متسجل قبل كده.");

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = phoneNumber,
            PhoneNumber = phoneNumber,
            PhoneNumberConfirmed = false, // no OTP step anymore — unverified until that comes back
            Email = email,
            FullName = dto.FullName.Trim(),
            AcceptedTermsAt = DateTime.UtcNow,
        };

        var createResult = await userManager.CreateAsync(user, dto.Password);
        if (!createResult.Succeeded)
            return ServiceResult<AuthResultDto>.Invalid(createResult.Errors.Select(e => e.Description));

        var profile = new JobSeekerProfile
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            FullName = user.FullName,
            NationalId = nationalId,
            MobileNumber = phoneNumber,
            Email = dto.Email,
        };
        await uow.Repository<JobSeekerProfile>().AddAsync(profile, ct);

        foreach (var office in offices)
        {
            await uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
            {
                Id = Guid.NewGuid(),
                JobSeekerId = profile.Id,
                OfficeId = office.Id,
                ReviewStatus = JobSeekerReviewStatus.Draft,
            }, ct);
        }

        await uow.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, isSuperAdmin: false, officeId: null, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            JobSeekerProfileId = profile.Id,
            Role = "JobSeeker",
            AccessToken = accessToken,
            ExpiresAt = expiresAt,
        });
    }

    public async Task<ServiceResult<AuthResultDto>> RegisterEmployerAsync(RegisterEmployerDto dto, CancellationToken ct = default)
    {
        // 2026-12-15: Egyptian mobile only, stored as "01XXXXXXXXX" (EgyptianMobile).
        var phoneNumber = EgyptianMobile.Normalize(dto.MobileNumber);
        if (phoneNumber is null) return ServiceResult<AuthResultDto>.Invalid(EgyptianMobile.InvalidMessage);

        // No OTP verification step here — removed 2026-11-23, temporary (LoginDto's doc comment).
        // El-Kedseen (2026-12-10): one office only — the company is attached to it automatically.
        var theOffice = await TheOffice.GetAsync(uow, ct);
        if (theOffice is null) return ServiceResult<AuthResultDto>.Invalid(TheOffice.UnavailableMessage);
        EmploymentOffice[] offices = [theOffice];

        // Same as RegisterJobSeekerAsync's own check — see its comment.
        if (!dto.AcceptTerms)
            return ServiceResult<AuthResultDto>.Invalid("لازم توافق على الشروط والأحكام وسياسة الخصوصية.");

        // 2026-12-03: business type, optional website, recruitment officer (name + phone required).
        if (dto.BusinessType is not { } businessType || !Enum.IsDefined(businessType))
            return ServiceResult<AuthResultDto>.Invalid("اختار نوع النشاط.");
        var (website, websiteError) = EmployerContactRules.NormalizeWebsite(dto.Website);
        if (websiteError is not null) return ServiceResult<AuthResultDto>.Invalid(websiteError);
        var contactError = EmployerContactRules.ValidateHiringContact(dto.HiringContactName, dto.HiringContactPhone)
            ?? EmployerContactRules.ValidatePhoneIfPresent(dto.HiringContactPhone);
        if (contactError is not null) return ServiceResult<AuthResultDto>.Invalid(contactError);
        // 2026-12-16: governorate, city, address and activity are required (EmployerRequiredFields).
        var missingFields = EmployerRequiredFields.Missing(new Employer
        {
            Governorate = dto.Governorate, City = dto.City, Address = dto.Address, BusinessActivity = dto.BusinessActivity,
        });
        if (missingFields.Count > 0) return ServiceResult<AuthResultDto>.Invalid(EmployerRequiredFields.MissingMessage(missingFields));

        if (await userManager.FindByNameAsync(phoneNumber) is not null)
            return ServiceResult<AuthResultDto>.Conflict("رقم الهاتف ده متسجل قبل كده.");

        var email = dto.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            return ServiceResult<AuthResultDto>.Conflict("البريد الإلكتروني ده متسجل قبل كده.");

        var otpError = await ConsumeEmailOtpTokenAsync(email, dto.OtpToken.Trim(), ct);
        if (otpError is not null) return ServiceResult<AuthResultDto>.Invalid(otpError);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = phoneNumber,
            PhoneNumber = phoneNumber,
            PhoneNumberConfirmed = false, // no OTP step anymore — unverified until that comes back
            Email = email,
            FullName = dto.RepresentativeName.Trim(),
            AcceptedTermsAt = DateTime.UtcNow,
        };

        var createResult = await userManager.CreateAsync(user, dto.Password);
        if (!createResult.Succeeded)
            return ServiceResult<AuthResultDto>.Invalid(createResult.Errors.Select(e => e.Description));

        var employer = new Employer
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            LegalName = dto.LegalName.Trim(),
            DisplayName = dto.DisplayName.Trim(),
            RepresentativeName = user.FullName,
            CompanyEmail = email,
            BusinessType = businessType,
            Website = website,
            Governorate = dto.Governorate?.Trim(),
            City = dto.City?.Trim(),
            Address = dto.Address?.Trim(),
            BusinessActivity = dto.BusinessActivity?.Trim(),
            HiringContactName = dto.HiringContactName.Trim(),
            HiringContactPhone = EmployerContactRules.NormalizePhone(dto.HiringContactPhone),
            HiringContactEmail = string.IsNullOrWhiteSpace(dto.HiringContactEmail) ? null : dto.HiringContactEmail.Trim(),
        };
        await uow.Repository<Employer>().AddAsync(employer, ct);

        foreach (var office in offices)
        {
            await uow.Repository<EmployerOfficeApplication>().AddAsync(new EmployerOfficeApplication
            {
                Id = Guid.NewGuid(),
                EmployerId = employer.Id,
                OfficeId = office.Id,
                VerificationStatus = EmployerVerificationStatus.Draft,
            }, ct);
        }

        await uow.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, isSuperAdmin: false, officeId: null, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            EmployerId = employer.Id,
            // 2026-12-09: was missing, so a company that just signed up was treated as company
            // staff on the frontend (no "ملف الشركة" link, /company-profile blocked) until it
            // signed out and in again. Whoever registers the company is its owner.
            IsEmployerOwner = true,
            Role = "Employer",
            AccessToken = accessToken,
            ExpiresAt = expiresAt,
        });
    }

    /// <summary>peppy-greeting-lighthouse.md's plan — mirrors RegisterEmployerAsync exactly, except
    /// every AdvertiserOfficeApplication row is created Approved directly (no document/KYC review
    /// step exists for this account type, unlike Employer — AdvertiserOfficeApplication's doc
    /// comment), so the advertiser can start a draft commercial ad against any office they just
    /// registered with immediately.</summary>
    public async Task<ServiceResult<AuthResultDto>> RegisterAdvertiserAsync(RegisterAdvertiserDto dto, CancellationToken ct = default)
    {
        // 2026-12-15: Egyptian mobile only, stored as "01XXXXXXXXX" (EgyptianMobile).
        var phoneNumber = EgyptianMobile.Normalize(dto.MobileNumber);
        if (phoneNumber is null) return ServiceResult<AuthResultDto>.Invalid(EgyptianMobile.InvalidMessage);

        // El-Kedseen (2026-12-10): one office only — the advertiser is attached to it automatically.
        var theOffice = await TheOffice.GetAsync(uow, ct);
        if (theOffice is null) return ServiceResult<AuthResultDto>.Invalid(TheOffice.UnavailableMessage);
        EmploymentOffice[] offices = [theOffice];

        // Same as RegisterJobSeekerAsync's own check — see its comment.
        if (!dto.AcceptTerms)
            return ServiceResult<AuthResultDto>.Invalid("لازم توافق على الشروط والأحكام وسياسة الخصوصية.");

        if (await userManager.FindByNameAsync(phoneNumber) is not null)
            return ServiceResult<AuthResultDto>.Conflict("رقم الهاتف ده متسجل قبل كده.");

        var email = dto.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            return ServiceResult<AuthResultDto>.Conflict("البريد الإلكتروني ده متسجل قبل كده.");

        var otpError = await ConsumeEmailOtpTokenAsync(email, dto.OtpToken.Trim(), ct);
        if (otpError is not null) return ServiceResult<AuthResultDto>.Invalid(otpError);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = phoneNumber,
            PhoneNumber = phoneNumber,
            PhoneNumberConfirmed = false,
            Email = email,
            FullName = dto.RepresentativeName?.Trim() is { Length: > 0 } rep ? rep : dto.DisplayName.Trim(),
            AcceptedTermsAt = DateTime.UtcNow,
        };

        var createResult = await userManager.CreateAsync(user, dto.Password);
        if (!createResult.Succeeded)
            return ServiceResult<AuthResultDto>.Invalid(createResult.Errors.Select(e => e.Description));

        var advertiser = new Advertiser
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            DisplayName = dto.DisplayName.Trim(),
            RepresentativeName = dto.RepresentativeName?.Trim(),
            CompanyEmail = email,
            CompanyPhone = phoneNumber,
        };
        await uow.Repository<Advertiser>().AddAsync(advertiser, ct);

        foreach (var office in offices)
        {
            await uow.Repository<AdvertiserOfficeApplication>().AddAsync(new AdvertiserOfficeApplication
            {
                Id = Guid.NewGuid(),
                AdvertiserId = advertiser.Id,
                OfficeId = office.Id,
                VerificationStatus = AdvertiserVerificationStatus.Approved,
                ApprovedAt = DateTime.UtcNow,
            }, ct);
        }

        await uow.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, isSuperAdmin: false, officeId: null, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            AdvertiserId = advertiser.Id,
            Role = "Advertiser",
            AccessToken = accessToken,
            ExpiresAt = expiresAt,
        });
    }

    public async Task<ServiceResult<AuthResultDto>> AcceptStaffInviteAsync(AcceptOfficeInviteDto dto, CancellationToken ct = default)
    {
        // Confirmed 2026-11-29, revised same day: InviteToken (from the emailed accept link)
        // identifies the invite — no phone number anywhere in this flow (AcceptOfficeInviteDto's
        // doc comment).
        var invite = await uow.Repository<OfficeStaffInvite>().FindAsync(
            i => i.InviteToken == dto.InviteToken && i.AcceptedAt == null, ct: ct);
        if (invite is null) return ServiceResult<AuthResultDto>.NotFound("الدعوة دي مش صحيحة أو اتقبلت قبل كده.");
        if (!invite.IsActive) // 2026-12-15: cancelled from "دعوات مستنية"
            return ServiceResult<AuthResultDto>.Invalid("الدعوة دي اتلغت — اطلب من مدير الخدمة أو مسئول الصلاحيات دعوة جديدة.");
        if (invite.ExpiresAt < DateTime.UtcNow)
            return ServiceResult<AuthResultDto>.Invalid("رابط الدعوة صلاحيته خلصت — اطلب من مدير الخدمة أو مسئول الصلاحيات دعوة جديدة.");

        // Re-check (InviteAsync already checked this when the invite was created, up to 7 days
        // ago — someone else could have registered with this email in the meantime).
        if (await userManager.FindByEmailAsync(invite.Email) is not null)
            return ServiceResult<AuthResultDto>.Conflict("البريد الإلكتروني ده متسجل قبل كده.");

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            // UserName = Email, not a phone number — this account type never collects one
            // (IdentityUser.PhoneNumber stays null, which the schema already allows). Login was
            // already by email for every account type, so nothing downstream needs a phone.
            UserName = invite.Email,
            Email = invite.Email, // set by the inviter — see InviteOfficeStaffDto's doc comment
            FullName = invite.FullName,
        };

        var createResult = await userManager.CreateAsync(user, dto.Password);
        if (!createResult.Succeeded)
            return ServiceResult<AuthResultDto>.Invalid(createResult.Errors.Select(e => e.Description));

        var membership = new UserOfficeMembership
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            OfficeId = invite.OfficeId,
            Role = invite.Role,
            MembershipStatus = MembershipStatus.Active,
        };
        await uow.Repository<UserOfficeMembership>().AddAsync(membership, ct);

        var grantCodes = invite.PermissionCodesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var templateCodes = invite.TemplateCodesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

        if (!invite.Role.IsFullAccess())
        {
            foreach (var code in grantCodes)
            {
                await uow.Repository<StaffPermissionGrant>().AddAsync(new StaffPermissionGrant
                {
                    Id = Guid.NewGuid(),
                    UserOfficeMembershipId = membership.Id,
                    PermissionCode = code,
                }, ct);
            }
            foreach (var code in templateCodes)
            {
                await uow.Repository<StaffRoleAssignment>().AddAsync(new StaffRoleAssignment
                {
                    Id = Guid.NewGuid(),
                    UserOfficeMembershipId = membership.Id,
                    TemplateCode = code,
                }, ct);
            }
        }

        // Same rule as login (EffectivePermissions) — this used to leave out the universal codes,
        // so a new staff member's first session had no dashboard until they signed in again.
        var permissionCodes = EffectivePermissions.Compute(invite.Role, templateCodes, grantCodes).ToList();

        invite.AcceptedAt = DateTime.UtcNow;
        uow.Repository<OfficeStaffInvite>().Update(invite);

        await uow.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, isSuperAdmin: false, officeId: membership.OfficeId, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            Role = invite.Role.ToString(),
            OfficeId = membership.OfficeId,
            PermissionCodes = permissionCodes,
            AccessToken = accessToken,
            ExpiresAt = expiresAt,
        });
    }

    public async Task<ServiceResult<AuthResultDto>> LoginAsync(LoginDto dto, CancellationToken ct = default)
    {
        var identifier = dto.Identifier.Trim();
        // Email (account, company or job-seeker email) — or, since 2026-12-08, a job seeker's
        // national ID (office data-entry workers have no email). No phone login until OTP comes
        // back (LoginDto's doc comment).
        var user = await userManager.FindByEmailAsync(identifier);

        if (user is null)
        {
            var emp = await uow.Repository<Employer>().FindAsync(e => e.CompanyEmail == identifier, ct: ct);
            if (emp is not null)
            {
                user = await userManager.FindByIdAsync(emp.UserId.ToString());
            }
        }
        if (user is null)
        {
            var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Email == identifier, ct: ct);
            if (profile is not null)
            {
                user = await userManager.FindByIdAsync(profile.UserId.ToString());
            }
        }
        if (user is null)
        {
            // Confirmed 2026-12-08: a worker registered by the office's data entry (no email of
            // their own) signs in with their national ID — unique across all job seekers.
            var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.NationalId == identifier, ct: ct);
            if (profile is not null)
            {
                user = await userManager.FindByIdAsync(profile.UserId.ToString());
            }
        }
        const string wrongCredentials = "البريد الإلكتروني/الرقم القومي أو كلمة المرور مش صحيحة.";
        if (user is null) return ServiceResult<AuthResultDto>.Invalid(wrongCredentials);

        // Confirmed 2026-12-03: lockout after 5 wrong passwords (InfrastructureDI's Lockout
        // options) — online password guessing used to be unlimited.
        if (await userManager.IsLockedOutAsync(user))
            return ServiceResult<AuthResultDto>.Forbidden("الحساب اتقفل مؤقتًا بسبب محاولات دخول غلط كتير — جرّب تاني بعد 15 دقيقة، أو استرجع كلمة المرور.");

        if (!await userManager.CheckPasswordAsync(user, dto.Password))
        {
            await userManager.AccessFailedAsync(user);
            return ServiceResult<AuthResultDto>.Invalid(wrongCredentials);
        }
        await userManager.ResetAccessFailedCountAsync(user);

        if (user.AccountStatus != AccountStatus.Active)
            return ServiceResult<AuthResultDto>.Forbidden("الحساب ده مش متفعّل.");

        var membership = await uow.Repository<Tawzeef.Domain.Entities.Offices.UserOfficeMembership>().FindAsync(
            m => m.UserId == user.Id && m.MembershipStatus == MembershipStatus.Active, ct: ct);

        // Confirmed 2026-12-03 (product owner): staff of a deactivated office can't sign in
        // (ActiveAccountTokenCheck also ends sessions that were already open).
        if (membership is not null && !user.IsSuperAdmin
            && !await uow.Repository<EmploymentOffice>().AnyAsync(o => o.Id == membership.OfficeId && o.Status == OfficeStatus.Active, ct))
            return ServiceResult<AuthResultDto>.Forbidden("مكتب التوظيف بتاعك متوقف حاليًا، فمينفعش تدخل لحد ما يتفعّل تاني.");

        string role;
        Guid? jobSeekerProfileId = null;
        Guid? employerId = null;
        Guid? advertiserId = null;
        var isEmployerOwner = false;
        if (user.IsSuperAdmin)
        {
            role = "SuperAdmin";
        }
        else if (membership is not null)
        {
            role = membership.Role.ToString();
        }
        else
        {
            var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == user.Id, ct: ct);
            if (profile is not null)
            {
                role = "JobSeeker";
                jobSeekerProfileId = profile.Id;
            }
            else
            {
                var employer = await EmployerAccounts.FindForUserAsync(uow, user.Id, ct);
                if (employer is not null)
                {
                    // The owner or (2026-12-08) one of the company's staff — same role.
                    role = "Employer";
                    employerId = employer.Id;
                    isEmployerOwner = employer.UserId == user.Id;
                }
                else
                {
                    // peppy-greeting-lighthouse.md's plan — the 4th and last bare-account type.
                    var advertiser = await uow.Repository<Tawzeef.Domain.Entities.Advertisers.Advertiser>().FindAsync(a => a.UserId == user.Id, ct: ct);
                    role = "Advertiser";
                    advertiserId = advertiser?.Id;
                }
            }
        }

        var permissionCodes = await ResolvePermissionCodesAsync(membership, ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, user.IsSuperAdmin, membership?.OfficeId, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            JobSeekerProfileId = jobSeekerProfileId,
            EmployerId = employerId,
            IsEmployerOwner = isEmployerOwner,
            AdvertiserId = advertiserId,
            Role = role,
            OfficeId = membership?.OfficeId,
            PermissionCodes = permissionCodes,
            AccessToken = accessToken,
            ExpiresAt = expiresAt,
        });
    }

    /// <summary>Mirrors Tawzeef.Infrastructure.Authorization.PermissionChecker's own resolution —
    /// OfficeAdmin holds every catalogued code within their office, OfficeStaff only the
    /// data-driven subset a StaffPermissionGrant row lists (RBAC_PERMISSIONS.md §1/§7).</summary>
    private async Task<List<string>> ResolvePermissionCodesAsync(Tawzeef.Domain.Entities.Offices.UserOfficeMembership? membership, CancellationToken ct)
    {
        if (membership is null) return [];

        var grants = await uow.Repository<Tawzeef.Domain.Entities.Offices.StaffPermissionGrant>().ListAsync(
            g => g.UserOfficeMembershipId == membership.Id, ct: ct);
        var templates = await uow.Repository<StaffRoleAssignment>().ListAsync(
            a => a.UserOfficeMembershipId == membership.Id, ct: ct);

        return EffectivePermissions.Compute(membership.Role, templates.Select(t => t.TemplateCode), grants.Select(g => g.PermissionCode)).ToList();
    }

    private static string GenerateNumericCode(int length)
    {
        Span<byte> bytes = stackalloc byte[length];
        RandomNumberGenerator.Fill(bytes);
        var chars = new char[length];
        for (var i = 0; i < length; i++) chars[i] = (char)('0' + bytes[i] % 10);
        return new string(chars);
    }

    private static string GenerateOpaqueToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

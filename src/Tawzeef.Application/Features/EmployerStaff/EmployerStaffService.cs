using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Auth;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.EmployerStaff;

public interface IEmployerStaffService
{
    Task<ServiceResult<EmployerStaffListDto>> ListAsync(Guid ownerUserId, CancellationToken ct = default);
    Task<ServiceResult> InviteAsync(Guid ownerUserId, InviteEmployerStaffDto dto, string? requestOrigin, CancellationToken ct = default);
    Task<ServiceResult> RemoveAsync(Guid ownerUserId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<List<EmployerActivityDto>>> ActivityAsync(Guid ownerUserId, int take, CancellationToken ct = default);
    Task<ServiceResult<EmployerCardDto>> GetCardAsync(Guid userId, CancellationToken ct = default);
    Task<ServiceResult<AuthResultDto>> AcceptInviteAsync(AcceptEmployerInviteDto dto, CancellationToken ct = default);

    /// <summary>"who did what" for a job ad — ignored for anyone not on a company account.</summary>
    Task LogAdAsync(Guid userId, Guid adId, string title, string verb, CancellationToken ct = default);

    /// <summary>Same for something done to an applicant ("{verb} — {applicant} على {ad}").</summary>
    Task LogApplicationAsync(Guid userId, Guid applicationId, string verb, CancellationToken ct = default);

    Task LogHiringFollowUpAsync(Guid userId, Guid reportId, CancellationToken ct = default);
}

/// <summary>Company staff accounts (confirmed 2026-12-08): the employer invites up to
/// EmployerAccounts.MaxStaff people once an office has approved the company; each sets their own
/// password from an emailed link and then works for the company (EmployerAccounts.FindForUserAsync)
/// without access to the company's profile/documents or its staff. Stopping a member closes their
/// account; what they did stays with the company.</summary>
public class EmployerStaffService(
    IUnitOfWork uow, UserManager<ApplicationUser> userManager, IEmailSender emailSender,
    IConfiguration configuration, IJwtTokenGenerator tokenGenerator) : IEmployerStaffService
{
    private const int InviteValidDays = 7;

    public async Task<ServiceResult<EmployerStaffListDto>> ListAsync(Guid ownerUserId, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == ownerUserId, ct: ct);
        if (employer is null) return ServiceResult<EmployerStaffListDto>.Forbidden("صاحب الشركة بس هو اللي يدير الموظفين.");

        var members = await uow.Repository<EmployerMember>().ListAsync(m => m.EmployerId == employer.Id, ct: ct);
        var now = DateTime.UtcNow;
        var invites = await uow.Repository<EmployerStaffInvite>().ListAsync(
            i => i.EmployerId == employer.Id && i.AcceptedAt == null && i.CancelledAt == null && i.ExpiresAt > now, ct: ct);
        var userIds = members.Select(m => m.UserId).ToList();
        var users = userIds.Count == 0 ? [] : (await uow.Repository<ApplicationUser>().ListAsync(u => userIds.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id);

        var list = members.OrderBy(m => m.Status).ThenBy(m => m.JoinedAt).Select(m => new EmployerStaffMemberDto
        {
            Id = m.Id,
            FullName = users.GetValueOrDefault(m.UserId)?.FullName ?? string.Empty,
            Email = users.GetValueOrDefault(m.UserId)?.Email ?? string.Empty,
            Status = m.Status.ToString(),
            JoinedAt = m.JoinedAt,
        }).ToList();
        list.AddRange(invites.OrderBy(i => i.CreationDate).Select(i => new EmployerStaffMemberDto
        {
            Id = i.Id, FullName = i.FullName, Email = i.Email, Status = "Invited", InviteExpiresAt = i.ExpiresAt,
        }));

        var used = members.Count(m => m.Status == EmployerMemberStatus.Active) + invites.Count;
        var approved = await IsApprovedAsync(employer.Id, ct);
        return ServiceResult<EmployerStaffListDto>.Success(new EmployerStaffListDto
        {
            Members = list,
            MaxStaff = EmployerAccounts.MaxStaff,
            UsedSeats = used,
            CanInvite = approved && used < EmployerAccounts.MaxStaff,
            CannotInviteReason = !approved ? "تقدر تضيف موظفين بعد ما مكتب توظيف يوافق على شركتك."
                : used >= EmployerAccounts.MaxStaff ? $"وصلت للحد الأقصى ({EmployerAccounts.MaxStaff} موظفين)." : null,
        });
    }

    public async Task<ServiceResult> InviteAsync(Guid ownerUserId, InviteEmployerStaffDto dto, string? requestOrigin, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == ownerUserId, ct: ct);
        if (employer is null) return ServiceResult.Forbidden("صاحب الشركة بس هو اللي يضيف موظفين.");
        if (!await IsApprovedAsync(employer.Id, ct))
            return ServiceResult.Invalid("تقدر تضيف موظفين بعد ما مكتب توظيف يوافق على شركتك.");

        var now = DateTime.UtcNow;
        var used = await uow.Repository<EmployerMember>().CountAsync(m => m.EmployerId == employer.Id && m.Status == EmployerMemberStatus.Active, ct)
            + await uow.Repository<EmployerStaffInvite>().CountAsync(i => i.EmployerId == employer.Id && i.AcceptedAt == null && i.CancelledAt == null && i.ExpiresAt > now, ct);
        if (used >= EmployerAccounts.MaxStaff)
            return ServiceResult.Invalid($"وصلت للحد الأقصى ({EmployerAccounts.MaxStaff} موظفين) — أوقف موظف أو الغي دعوة الأول.");

        var email = dto.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            return ServiceResult.Conflict("البريد الإلكتروني ده متسجل بحساب تاني بالفعل.");
        if (await uow.Repository<EmployerStaffInvite>().AnyAsync(i => i.Email == email && i.AcceptedAt == null && i.CancelledAt == null && i.ExpiresAt > now, ct)
            || await uow.Repository<Domain.Entities.Offices.OfficeStaffInvite>().AnyAsync(i => i.Email == email && i.AcceptedAt == null && i.ExpiresAt > now, ct))
            return ServiceResult.Conflict("فيه دعوة متبعتة للبريد الإلكتروني ده لسه مستنية الرد.");

        var invite = new EmployerStaffInvite
        {
            Id = Guid.NewGuid(),
            EmployerId = employer.Id,
            Email = email,
            FullName = dto.FullName.Trim(),
            InviteToken = RandomNumberGenerator.GetHexString(48),
            ExpiresAt = now.AddDays(InviteValidDays),
            InvitedBy = ownerUserId,
        };
        await uow.Repository<EmployerStaffInvite>().AddAsync(invite, ct);
        await EmployerAccounts.LogAsync(uow, employer.Id, ownerUserId, $"دعا \"{invite.FullName}\" ({email}) كموظف", nameof(EmployerStaffInvite), invite.Id, ct);
        await uow.SaveChangesAsync(ct);

        var configured = (configuration["App:FrontendBaseUrl"] ?? string.Empty).Trim();
        var baseUrl = (string.IsNullOrEmpty(configured) ? requestOrigin ?? string.Empty : configured).TrimEnd('/');
        await emailSender.SendAsync(email, "دعوة للانضمام لتوظيف",
            $"\"{employer.DisplayName}\" دعتك كموظف على حساب الشركة في منصة توظيف.\n\n" +
            $"عشان تكمّل حسابك وتختار كلمة المرور، افتح الرابط ده:\n{baseUrl}/accept-employer-invite?token={invite.InviteToken}\n\n" +
            $"الرابط ده شغال لمدة {InviteValidDays} أيام.", ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> RemoveAsync(Guid ownerUserId, Guid id, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == ownerUserId, ct: ct);
        if (employer is null) return ServiceResult.Forbidden("صاحب الشركة بس هو اللي يدير الموظفين.");

        var member = await uow.Repository<EmployerMember>().FindAsync(m => m.Id == id && m.EmployerId == employer.Id, ct: ct);
        if (member is not null)
        {
            if (member.Status == EmployerMemberStatus.Revoked) return ServiceResult.Success();
            member.Status = EmployerMemberStatus.Revoked;
            uow.Repository<EmployerMember>().Update(member);
            var user = await userManager.FindByIdAsync(member.UserId.ToString());
            if (user is not null)
            {
                // Closes the account and ends open sessions (security stamp).
                user.AccountStatus = AccountStatus.Deactivated;
                await userManager.UpdateAsync(user);
                await userManager.UpdateSecurityStampAsync(user);
            }
            await EmployerAccounts.LogAsync(uow, employer.Id, ownerUserId, $"أوقف الموظف \"{user?.FullName}\"", nameof(EmployerMember), member.Id, ct);
            await uow.SaveChangesAsync(ct);
            return ServiceResult.Success();
        }

        var invite = await uow.Repository<EmployerStaffInvite>().FindAsync(
            i => i.Id == id && i.EmployerId == employer.Id && i.AcceptedAt == null && i.CancelledAt == null, ct: ct);
        if (invite is null) return ServiceResult.NotFound("الموظف ده مش موجود في شركتك.");
        invite.CancelledAt = DateTime.UtcNow;
        uow.Repository<EmployerStaffInvite>().Update(invite);
        await EmployerAccounts.LogAsync(uow, employer.Id, ownerUserId, $"ألغى دعوة \"{invite.FullName}\"", nameof(EmployerStaffInvite), invite.Id, ct);
        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<List<EmployerActivityDto>>> ActivityAsync(Guid ownerUserId, int take, CancellationToken ct = default)
    {
        var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == ownerUserId, ct: ct);
        if (employer is null) return ServiceResult<List<EmployerActivityDto>>.Forbidden("سجل الشركة لصاحب الشركة بس.");

        var rows = (await uow.Repository<EmployerActivity>().ListAsync(a => a.EmployerId == employer.Id, ct: ct))
            .OrderByDescending(a => a.At).Take(take is > 0 and <= 500 ? take : 200).ToList();
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var names = ids.Count == 0 ? [] : (await uow.Repository<ApplicationUser>().ListAsync(u => ids.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);
        return ServiceResult<List<EmployerActivityDto>>.Success(rows.Select(r => new EmployerActivityDto
        {
            Action = r.Action, ByName = names.GetValueOrDefault(r.UserId), ByOwner = r.UserId == employer.UserId,
            RelatedType = r.RelatedType, RelatedId = r.RelatedId, At = r.At,
        }).ToList());
    }

    public async Task<ServiceResult<EmployerCardDto>> GetCardAsync(Guid userId, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return ServiceResult<EmployerCardDto>.NotFound("مفيش شركة مربوطة بالحساب ده.");
        return ServiceResult<EmployerCardDto>.Success(new EmployerCardDto
        {
            Id = employer.Id,
            DisplayName = employer.DisplayName,
            LogoUrl = FileVersion.Url($"/api/employers/{employer.Id}/logo", employer.LogoStorageKey),
            IsOwner = employer.UserId == userId,
        });
    }

    public async Task<ServiceResult<AuthResultDto>> AcceptInviteAsync(AcceptEmployerInviteDto dto, CancellationToken ct = default)
    {
        var invite = await uow.Repository<EmployerStaffInvite>().FindAsync(
            i => i.InviteToken == dto.InviteToken && i.AcceptedAt == null, ct: ct);
        if (invite is null) return ServiceResult<AuthResultDto>.NotFound("الدعوة دي مش صحيحة أو اتقبلت قبل كده.");
        // 2026-12-16: say so, like the office invite does — "invalid or accepted" confused people.
        if (invite.CancelledAt is not null)
            return ServiceResult<AuthResultDto>.Invalid("صاحب الشركة لغى الدعوة دي — اطلب منه دعوة جديدة لو محتاجها.");
        if (invite.ExpiresAt < DateTime.UtcNow)
            return ServiceResult<AuthResultDto>.Invalid("رابط الدعوة صلاحيته خلصت — اطلب من صاحب الشركة دعوة جديدة.");
        if (await userManager.FindByEmailAsync(invite.Email) is not null)
            return ServiceResult<AuthResultDto>.Conflict("البريد الإلكتروني ده متسجل قبل كده.");

        var employer = await uow.Repository<Employer>().FindAsync(e => e.Id == invite.EmployerId, ct: ct);
        if (employer is null) return ServiceResult<AuthResultDto>.NotFound("الشركة دي مش موجودة.");
        var activeCount = await uow.Repository<EmployerMember>().CountAsync(m => m.EmployerId == employer.Id && m.Status == EmployerMemberStatus.Active, ct);
        if (activeCount >= EmployerAccounts.MaxStaff)
            return ServiceResult<AuthResultDto>.Invalid("الشركة وصلت للحد الأقصى من الموظفين — كلّم صاحب الشركة.");

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = invite.Email, Email = invite.Email, FullName = invite.FullName, AcceptedTermsAt = DateTime.UtcNow,
        };
        var created = await userManager.CreateAsync(user, dto.Password);
        if (!created.Succeeded) return ServiceResult<AuthResultDto>.Invalid(created.Errors.Select(e => e.Description));

        await uow.Repository<EmployerMember>().AddAsync(new EmployerMember
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, UserId = user.Id, InvitedBy = invite.InvitedBy,
        }, ct);
        invite.AcceptedAt = DateTime.UtcNow;
        uow.Repository<EmployerStaffInvite>().Update(invite);
        await EmployerAccounts.LogAsync(uow, employer.Id, user.Id, "انضم للشركة كموظف", ct: ct);
        await uow.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = tokenGenerator.GenerateToken(user.Id, user.FullName, isSuperAdmin: false, officeId: null, user.SecurityStamp);
        return ServiceResult<AuthResultDto>.Success(new AuthResultDto
        {
            UserId = user.Id, FullName = user.FullName, EmployerId = employer.Id, IsEmployerOwner = false,
            Role = "Employer", AccessToken = accessToken, ExpiresAt = expiresAt,
        });
    }

    public async Task LogAdAsync(Guid userId, Guid adId, string title, string verb, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return;
        await EmployerAccounts.LogAsync(uow, employer.Id, userId, $"{verb} \"{title}\"", "JobAdvertisement", adId, ct);
        await uow.SaveChangesAsync(ct);
    }

    public async Task LogApplicationAsync(Guid userId, Guid applicationId, string verb, CancellationToken ct = default)
    {
        var employer = await EmployerAccounts.FindForUserAsync(uow, userId, ct);
        if (employer is null) return;
        var application = await uow.Repository<Domain.Entities.JobApplications.JobApplication>().FindAsync(a => a.Id == applicationId, ct: ct);
        if (application is null) return;
        var seeker = await uow.Repository<Domain.Entities.JobSeekers.JobSeekerProfile>().FindAsync(p => p.Id == application.JobSeekerId, ct: ct);
        var ad = await uow.Repository<Domain.Entities.JobAdvertisements.JobAdvertisement>().FindAsync(a => a.Id == application.JobAdvertisementId, ct: ct);
        await EmployerAccounts.LogAsync(uow, employer.Id, userId, $"{verb} — {seeker?.FullName} على \"{ad?.Title}\"", "JobApplication", applicationId, ct);
        await uow.SaveChangesAsync(ct);
    }

    public async Task LogHiringFollowUpAsync(Guid userId, Guid reportId, CancellationToken ct = default)
    {
        var report = await uow.Repository<Domain.Entities.Interviews.HiringFollowUpReport>().FindAsync(r => r.Id == reportId, ct: ct);
        if (report?.JobApplicationId is { } applicationId)
            await LogApplicationAsync(userId, applicationId, "رد على متابعة التعيين", ct);
    }

    /// <summary>Approved (and cooperating) at one office or more.</summary>
    private Task<bool> IsApprovedAsync(Guid employerId, CancellationToken ct) =>
        uow.Repository<EmployerOfficeApplication>().AnyAsync(
            a => a.EmployerId == employerId && a.VerificationStatus == EmployerVerificationStatus.Approved && a.CooperationStatus == EmployerCooperationStatus.Active, ct);
}

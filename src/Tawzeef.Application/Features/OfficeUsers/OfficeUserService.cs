using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.OfficeUsers;

/// <summary>Office staff and their permissions (2026-12-08 redesign): مدير الخدمة (OfficeAdmin)
/// holds everything and manages anyone but the last admin; every other member holds role templates
/// (OfficeRoleTemplates) plus individual extras. مسئول الصلاحيات (a staff member with
/// officeusers.*) manages staff only — never themselves, مدير الخدمة, أبونا or another permissions
/// manager — and can't hand out the permissions-manager/أبونا templates or officeusers.* codes.</summary>
public class OfficeUserService(
    IUnitOfWork uow, UserManager<ApplicationUser> userManager, IEmailSender emailSender, IConfiguration configuration)
    : IOfficeUserService
{
    private const int InviteValidDays = 7;
    public const string OfficeAdminArabicLabel = "مدير الخدمة";
    public const string OfficeStaffArabicLabel = "موظف مكتب";

    public async Task<ServiceResult> InviteAsync(
        Guid inviterId, bool inviterIsSuperAdmin, Guid? inviterOfficeId, InviteOfficeStaffDto dto, CancellationToken ct = default,
        string? requestOrigin = null)
    {
        Guid officeId;
        bool callerIsAdmin;
        if (inviterIsSuperAdmin)
        {
            // El-Kedseen (2026-12-10): one office only — the SuperAdmin invites into it (TheOffice);
            // a passed OfficeId is still honoured if it's that same office.
            var theOffice = await TheOffice.GetAsync(uow, ct);
            if (theOffice is null) return ServiceResult.Invalid(TheOffice.UnavailableMessage);
            officeId = dto.OfficeId ?? theOffice.Id;
            callerIsAdmin = true;
        }
        else
        {
            // Always the inviter's own office — never escalate by targeting another office.
            officeId = inviterOfficeId!.Value;
            callerIsAdmin = await IsOfficeAdminAsync(officeId, inviterId, ct);
        }

        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId && o.Status == OfficeStatus.Active, ct: ct);
        if (office is null) return ServiceResult.Invalid("اختار مكتب فعّال وصالح.");

        if (dto.Role is not (OfficeRole.OfficeAdmin or OfficeRole.OfficeStaff))
            return ServiceResult.Invalid("الدور ده مبقاش موجود — اختار موظف مكتب وحدد أدواره.");
        if (dto.Role == OfficeRole.OfficeAdmin && !callerIsAdmin)
            return ServiceResult.Forbidden("مدير الخدمة بس هو اللي يقدر يدعي مدير خدمة.");

        var email = dto.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            return ServiceResult.Conflict("البريد الإلكتروني ده متسجل بحساب تاني بالفعل.");

        // Only an invite that can still be accepted blocks a new one (2026-12-03).
        var now = DateTime.UtcNow;
        var hasPendingInvite = await uow.Repository<OfficeStaffInvite>().AnyAsync(
            i => i.Email == email && i.AcceptedAt == null && i.IsActive && i.ExpiresAt > now, ct);
        if (hasPendingInvite) return ServiceResult.Conflict("فيه دعوة متبعتة للبريد الإلكتروني ده لسه مستنية الرد.");

        var templateCodes = dto.TemplateCodes.Distinct().ToList();
        var permissionCodes = dto.PermissionCodes.Distinct().ToList();
        if (dto.Role.IsFullAccess())
        {
            if (templateCodes.Count > 0 || permissionCodes.Count > 0)
                return ServiceResult.Invalid("مدير الخدمة بياخد كل الصلاحيات أوتوماتيك — متختارلوش أدوار أو صلاحيات.");
        }
        else
        {
            if (templateCodes.Count == 0 && permissionCodes.Count == 0)
                return ServiceResult.Invalid("اختار دور واحد على الأقل أو صلاحية للموظف.");
            var invalid = ValidateAssignment(templateCodes, permissionCodes, callerIsAdmin);
            if (invalid is not null) return ServiceResult.Invalid(invalid);
        }

        var invite = new OfficeStaffInvite
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            Email = email,
            FullName = dto.FullName.Trim(),
            Role = dto.Role,
            TemplateCodesCsv = string.Join(',', templateCodes),
            PermissionCodesCsv = string.Join(',', permissionCodes),
            InvitedBy = inviterId,
            InviteToken = RandomNumberGenerator.GetHexString(48),
            ExpiresAt = DateTime.UtcNow.AddDays(InviteValidDays),
        };
        await uow.Repository<OfficeStaffInvite>().AddAsync(invite, ct);
        await uow.SaveChangesAsync(ct);

        await SendInviteEmailAsync(invite, office, requestOrigin, ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<IReadOnlyList<OfficeStaffInviteDto>>> ListPendingInvitesAsync(
        Guid officeId, Guid actingUserId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var callerIsAdmin = await IsOfficeAdminAsync(officeId, actingUserId, ct);
        var invites = await uow.Repository<OfficeStaffInvite>().ListAsync(
            i => i.OfficeId == officeId && i.AcceptedAt == null && i.IsActive, ct: ct);

        IReadOnlyList<OfficeStaffInviteDto> result = invites
            .OrderByDescending(i => i.CreationDate)
            .Select(i => new OfficeStaffInviteDto
            {
                Id = i.Id,
                FullName = i.FullName,
                Email = i.Email,
                Role = i.Role.ToString(),
                TemplateNames = SplitCodes(i.TemplateCodesCsv).Select(c => OfficeRoleTemplates.Find(c)?.Name ?? c).ToList(),
                SentAt = i.ModifiedDate ?? i.CreationDate,
                ExpiresAt = i.ExpiresAt,
                IsExpired = i.ExpiresAt <= now,
                CanManage = CanManageInvite(i, callerIsAdmin) is null,
            })
            .ToList();
        return ServiceResult<IReadOnlyList<OfficeStaffInviteDto>>.Success(result);
    }

    public async Task<ServiceResult> ResendInviteAsync(
        Guid officeId, Guid actingUserId, Guid inviteId, CancellationToken ct = default, string? requestOrigin = null)
    {
        var (invite, error) = await LoadManageableInviteAsync(officeId, actingUserId, inviteId, ct);
        if (error is not null) return error;

        if (await userManager.FindByEmailAsync(invite!.Email) is not null)
            return ServiceResult.Conflict("البريد الإلكتروني ده اتسجل بحساب بالفعل — مفيش داعي للدعوة.");
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId && o.Status == OfficeStatus.Active, ct: ct);
        if (office is null) return ServiceResult.Invalid("اختار مكتب فعّال وصالح.");

        invite.InviteToken = RandomNumberGenerator.GetHexString(48); // the old link stops working
        invite.ExpiresAt = DateTime.UtcNow.AddDays(InviteValidDays);
        invite.ModifiedBy = actingUserId;
        invite.ModifiedDate = DateTime.UtcNow;
        uow.Repository<OfficeStaffInvite>().Update(invite);
        await uow.SaveChangesAsync(ct);

        await SendInviteEmailAsync(invite, office, requestOrigin, ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> CancelInviteAsync(Guid officeId, Guid actingUserId, Guid inviteId, CancellationToken ct = default)
    {
        var (invite, error) = await LoadManageableInviteAsync(officeId, actingUserId, inviteId, ct);
        if (error is not null) return error;

        invite!.IsActive = false; // AuthService.AcceptStaffInviteAsync refuses it from now on
        invite.ModifiedBy = actingUserId;
        invite.ModifiedDate = DateTime.UtcNow;
        uow.Repository<OfficeStaffInvite>().Update(invite);
        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    private async Task<(OfficeStaffInvite? Invite, ServiceResult? Error)> LoadManageableInviteAsync(
        Guid officeId, Guid actingUserId, Guid inviteId, CancellationToken ct)
    {
        var invite = await uow.Repository<OfficeStaffInvite>().FindAsync(
            i => i.Id == inviteId && i.OfficeId == officeId && i.AcceptedAt == null && i.IsActive, ct: ct);
        if (invite is null) return (null, ServiceResult.NotFound("الدعوة دي مش موجودة أو اتقبلت أو اتلغت."));

        var blocked = CanManageInvite(invite, await IsOfficeAdminAsync(officeId, actingUserId, ct));
        return blocked is null ? (invite, null) : (null, ServiceResult.Forbidden(blocked));
    }

    /// <summary>Same rules as sending it: only مدير الخدمة handles a مدير الخدمة invite or one with
    /// the manager-only roles/permissions.</summary>
    private static string? CanManageInvite(OfficeStaffInvite invite, bool callerIsAdmin)
    {
        if (invite.Role.IsFullAccess())
            return callerIsAdmin ? null : "مدير الخدمة بس هو اللي يقدر يدير دعوة مدير خدمة.";
        return ValidateAssignment(SplitCodes(invite.TemplateCodesCsv), SplitCodes(invite.PermissionCodesCsv), callerIsAdmin);
    }

    private static List<string> SplitCodes(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>The invite email — sent on invite and on "إعادة إرسال".</summary>
    private async Task SendInviteEmailAsync(OfficeStaffInvite invite, EmploymentOffice office, string? requestOrigin, CancellationToken ct)
    {
        // 2026-12-06: the configured URL wins; otherwise the site the inviting admin is using.
        var configured = (configuration["App:FrontendBaseUrl"] ?? string.Empty).Trim();
        var frontendBaseUrl = (string.IsNullOrEmpty(configured) ? requestOrigin ?? string.Empty : configured).TrimEnd('/');
        var acceptLink = $"{frontendBaseUrl}/accept-invite?token={invite.InviteToken}";
        var roleLabel = invite.Role.IsFullAccess()
            ? OfficeAdminArabicLabel
            : string.Join(" + ", SplitCodes(invite.TemplateCodesCsv).Select(c => OfficeRoleTemplates.Find(c)?.Name ?? c).DefaultIfEmpty(OfficeStaffArabicLabel));
        var officeName = office.ArName ?? office.Name;
        await emailSender.SendAsync(
            invite.Email,
            "دعوة للانضمام لتوظيف",
            $"اتدعيت كـ \"{roleLabel}\" في \"{officeName}\" على منصة توظيف.\n\n" +
            $"عشان تكمّل حسابك وتختار كلمة المرور، افتح الرابط ده:\n{acceptLink}\n\n" +
            $"الرابط ده شغال لمدة {InviteValidDays} أيام.",
            ct);
    }

    public async Task<ServiceResult<IReadOnlyList<OfficeUserDto>>> ListAsync(Guid officeId, Guid actingUserId, CancellationToken ct = default)
    {
        var memberships = await uow.Repository<UserOfficeMembership>().ListAsync(m => m.OfficeId == officeId, ct: ct);
        var membershipIds = memberships.Select(m => m.Id).ToList();
        var (templatesByMembership, grantsByMembership) = await LoadAssignmentsAsync(membershipIds, ct);
        var caller = memberships.FirstOrDefault(m => m.UserId == actingUserId && m.MembershipStatus == MembershipStatus.Active);

        var result = new List<OfficeUserDto>();
        foreach (var m in memberships.OrderBy(m => m.Role != OfficeRole.OfficeAdmin).ThenBy(m => m.CreationDate))
        {
            var user = await userManager.FindByIdAsync(m.UserId.ToString());
            var templates = templatesByMembership.GetValueOrDefault(m.Id, []);
            var grants = grantsByMembership.GetValueOrDefault(m.Id, []);
            result.Add(ToDto(m, user, templates, grants,
                canManage: caller is not null && m.MembershipStatus == MembershipStatus.Active
                    && CanManage(caller, templatesByMembership.GetValueOrDefault(caller.Id, []), m, templates) is null));
        }

        return ServiceResult<IReadOnlyList<OfficeUserDto>>.Success(result);
    }

    public async Task<ServiceResult<OfficeUserDto>> UpdatePermissionsAsync(
        Guid officeId, Guid actingUserId, Guid membershipId, UpdateOfficeUserPermissionsDto dto, CancellationToken ct = default)
    {
        var membership = await uow.Repository<UserOfficeMembership>().FindAsync(m => m.Id == membershipId && m.OfficeId == officeId, ct: ct);
        if (membership is null) return ServiceResult<OfficeUserDto>.NotFound("المستخدم ده مش موجود في المكتب.");
        if (membership.MembershipStatus != MembershipStatus.Active)
            return ServiceResult<OfficeUserDto>.Invalid("الموظف ده متوقف — مينفعش تعدّل صلاحياته.");

        var caller = await uow.Repository<UserOfficeMembership>().FindAsync(
            m => m.OfficeId == officeId && m.UserId == actingUserId && m.MembershipStatus == MembershipStatus.Active, ct: ct);
        if (caller is null) return ServiceResult<OfficeUserDto>.Forbidden("مش عضو في المكتب ده.");

        var (templatesByMembership, _) = await LoadAssignmentsAsync([caller.Id, membership.Id], ct);
        var denied = CanManage(caller, templatesByMembership.GetValueOrDefault(caller.Id, []), membership, templatesByMembership.GetValueOrDefault(membership.Id, []));
        if (denied is not null) return ServiceResult<OfficeUserDto>.Forbidden(denied);

        var templateCodes = dto.TemplateCodes.Distinct().ToList();
        var permissionCodes = dto.PermissionCodes.Distinct().ToList();
        var invalid = ValidateAssignment(templateCodes, permissionCodes, caller.Role.IsFullAccess());
        if (invalid is not null) return ServiceResult<OfficeUserDto>.Invalid(invalid);

        foreach (var g in await uow.Repository<StaffPermissionGrant>().ListAsync(g => g.UserOfficeMembershipId == membershipId, ct: ct))
            uow.Repository<StaffPermissionGrant>().Delete(g);
        foreach (var a in await uow.Repository<StaffRoleAssignment>().ListAsync(a => a.UserOfficeMembershipId == membershipId, ct: ct))
            uow.Repository<StaffRoleAssignment>().Delete(a);

        foreach (var code in permissionCodes)
            await uow.Repository<StaffPermissionGrant>().AddAsync(new StaffPermissionGrant
            {
                Id = Guid.NewGuid(), UserOfficeMembershipId = membershipId, PermissionCode = code,
            }, ct);
        foreach (var code in templateCodes)
            await uow.Repository<StaffRoleAssignment>().AddAsync(new StaffRoleAssignment
            {
                Id = Guid.NewGuid(), UserOfficeMembershipId = membershipId, TemplateCode = code,
            }, ct);

        await uow.SaveChangesAsync(ct);

        var user = await userManager.FindByIdAsync(membership.UserId.ToString());
        return ServiceResult<OfficeUserDto>.Success(ToDto(membership, user, templateCodes, permissionCodes, canManage: true));
    }

    public async Task<ServiceResult> DeactivateAsync(Guid officeId, Guid actingUserId, Guid membershipId, CancellationToken ct = default)
    {
        var membership = await uow.Repository<UserOfficeMembership>().FindAsync(m => m.Id == membershipId && m.OfficeId == officeId, ct: ct);
        if (membership is null) return ServiceResult.NotFound("المستخدم ده مش موجود في المكتب.");

        if (membership.UserId == actingUserId)
            return ServiceResult.Invalid("مينفعش تلغي صلاحيتك إنت نفسك.");

        var caller = await uow.Repository<UserOfficeMembership>().FindAsync(
            m => m.OfficeId == officeId && m.UserId == actingUserId && m.MembershipStatus == MembershipStatus.Active, ct: ct);
        if (caller is null) return ServiceResult.Forbidden("مش عضو في المكتب ده.");

        var (templatesByMembership, _) = await LoadAssignmentsAsync([caller.Id, membership.Id], ct);
        var denied = CanManage(caller, templatesByMembership.GetValueOrDefault(caller.Id, []), membership, templatesByMembership.GetValueOrDefault(membership.Id, []));
        if (denied is not null) return ServiceResult.Forbidden(denied);

        if (membership.Role == OfficeRole.OfficeAdmin)
        {
            var otherActiveAdmins = await uow.Repository<UserOfficeMembership>().CountAsync(
                m => m.OfficeId == officeId && m.Role == OfficeRole.OfficeAdmin
                    && m.MembershipStatus == MembershipStatus.Active && m.Id != membershipId,
                ct);
            if (otherActiveAdmins == 0)
                return ServiceResult.Invalid("ده آخر مدير خدمة في المكتب — ادعي مدير خدمة تاني قبل ما توقف ده.");
        }

        membership.MembershipStatus = MembershipStatus.Revoked;
        uow.Repository<UserOfficeMembership>().Update(membership);

        var user = await userManager.FindByIdAsync(membership.UserId.ToString());
        if (user is not null)
        {
            user.AccountStatus = AccountStatus.Deactivated;
            await userManager.UpdateAsync(user);
        }

        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public OfficePermissionCatalogueDto GetCatalogue() => new()
    {
        Templates = OfficeRoleTemplates.All.Select(ToTemplateDto).ToList(),
        Permissions = PermissionCatalogue.StaffGrantable.Select(ToLabelDto).ToList(),
        ManagerOnlyTemplateCodes = [.. OfficeRoleTemplates.ManagerOnlyTemplates],
        ManagerOnlyPermissionCodes = [.. PermissionCatalogue.PermissionManagementCodes],
    };

    public async Task<ServiceResult<MyOfficePermissionsDto>> GetMyPermissionsAsync(Guid officeId, Guid userId, CancellationToken ct = default)
    {
        var membership = await uow.Repository<UserOfficeMembership>().FindAsync(
            m => m.OfficeId == officeId && m.UserId == userId && m.MembershipStatus == MembershipStatus.Active, ct: ct);
        if (membership is null) return ServiceResult<MyOfficePermissionsDto>.NotFound("مش عضو في المكتب ده.");

        var (templatesByMembership, grantsByMembership) = await LoadAssignmentsAsync([membership.Id], ct);
        var templates = templatesByMembership.GetValueOrDefault(membership.Id, []);
        var effective = EffectivePermissions.Compute(membership.Role, templates, grantsByMembership.GetValueOrDefault(membership.Id, []));

        return ServiceResult<MyOfficePermissionsDto>.Success(new MyOfficePermissionsDto
        {
            Role = membership.Role.ToString(),
            IsFullAccess = membership.Role.IsFullAccess(),
            Templates = templates.Select(OfficeRoleTemplates.Find).OfType<OfficeRoleTemplate>().Select(ToTemplateDto).ToList(),
            Permissions = PermissionCatalogue.StaffGrantable.Where(p => effective.Contains(p.Code)).Select(ToLabelDto).ToList(),
            PermissionCodes = [.. effective],
        });
    }

    /// <summary>Null when the caller may change/deactivate the target, otherwise why not.</summary>
    private static string? CanManage(UserOfficeMembership caller, List<string> callerTemplates, UserOfficeMembership target, List<string> targetTemplates)
    {
        if (caller.Id == target.Id) return "مينفعش تعدّل صلاحياتك إنت نفسك.";
        if (caller.Role.IsFullAccess()) return null;
        if (target.Role.IsFullAccess()) return "مينفعش تعدّل على مدير الخدمة.";
        if (targetTemplates.Contains(OfficeRoleTemplates.Father)) return "مينفعش تعدّل على أبونا.";
        if (targetTemplates.Contains(OfficeRoleTemplates.PermissionsManager)) return "مينفعش تعدّل على مسئول صلاحيات تاني.";
        return null;
    }

    /// <summary>Validates templates + extras. A non-OfficeAdmin caller (مسئول الصلاحيات) can't hand
    /// out the manager-only templates or the permission-management codes.</summary>
    private static string? ValidateAssignment(List<string> templateCodes, List<string> permissionCodes, bool callerIsAdmin)
    {
        var unknownTemplates = templateCodes.Where(c => OfficeRoleTemplates.Find(c) is null).ToList();
        if (unknownTemplates.Count > 0) return $"أدوار مش معروفة: {string.Join("، ", unknownTemplates)}.";

        var grantable = PermissionCatalogue.StaffGrantable.Select(p => p.Code).ToHashSet();
        var unknown = permissionCodes.Where(c => !grantable.Contains(c)).ToList();
        if (unknown.Count > 0) return $"صلاحيات مش ممكن تتدّي لموظف: {string.Join("، ", unknown)}.";

        if (!callerIsAdmin)
        {
            var blockedTemplates = templateCodes.Where(c => OfficeRoleTemplates.ManagerOnlyTemplates.Contains(c)).ToList();
            if (blockedTemplates.Count > 0)
                return $"مدير الخدمة بس هو اللي يدّي دور: {string.Join("، ", blockedTemplates.Select(c => OfficeRoleTemplates.Find(c)!.Name))}.";
            if (permissionCodes.Any(c => PermissionCatalogue.PermissionManagementCodes.Contains(c)))
                return "مدير الخدمة بس هو اللي يدّي صلاحيات إدارة الموظفين.";
        }

        return null;
    }

    private async Task<bool> IsOfficeAdminAsync(Guid officeId, Guid userId, CancellationToken ct) =>
        await uow.Repository<UserOfficeMembership>().AnyAsync(
            m => m.OfficeId == officeId && m.UserId == userId && m.MembershipStatus == MembershipStatus.Active && m.Role == OfficeRole.OfficeAdmin, ct);

    private async Task<(Dictionary<Guid, List<string>> Templates, Dictionary<Guid, List<string>> Grants)> LoadAssignmentsAsync(
        List<Guid> membershipIds, CancellationToken ct)
    {
        if (membershipIds.Count == 0) return ([], []);
        var templates = await uow.Repository<StaffRoleAssignment>().ListAsync(a => membershipIds.Contains(a.UserOfficeMembershipId), ct: ct);
        var grants = await uow.Repository<StaffPermissionGrant>().ListAsync(g => membershipIds.Contains(g.UserOfficeMembershipId), ct: ct);
        return (
            templates.GroupBy(a => a.UserOfficeMembershipId).ToDictionary(g => g.Key, g => g.Select(x => x.TemplateCode).ToList()),
            grants.GroupBy(g => g.UserOfficeMembershipId).ToDictionary(g => g.Key, g => g.Select(x => x.PermissionCode).ToList()));
    }

    private static OfficeUserDto ToDto(UserOfficeMembership m, ApplicationUser? user, List<string> templates, List<string> grants, bool canManage) => new()
    {
        MembershipId = m.Id,
        UserId = m.UserId,
        FullName = user?.FullName ?? string.Empty,
        Email = user?.Email ?? string.Empty,
        MobileNumber = user?.PhoneNumber ?? string.Empty,
        Role = m.Role.ToString(),
        MembershipStatus = m.MembershipStatus.ToString(),
        TemplateCodes = templates,
        PermissionCodes = grants,
        EffectivePermissionCodes = [.. EffectivePermissions.Compute(m.Role, templates, grants)],
        CanManage = canManage,
    };

    private static OfficeRoleTemplateDto ToTemplateDto(OfficeRoleTemplate t) => new()
    {
        Code = t.Code, Name = t.Name, Duties = t.Duties, PermissionCodes = [.. t.PermissionCodes],
    };

    private static OfficePermissionLabelDto ToLabelDto(StaffPermissionLabel p) => new()
    {
        Code = p.Code, Group = p.Group, Label = p.Label,
    };
}

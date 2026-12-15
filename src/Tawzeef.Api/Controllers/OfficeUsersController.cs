using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.OfficeUsers;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>RBAC_PERMISSIONS.md §2/§3: OfficeAdmin-only, never grantable to OfficeStaff (footnote
/// 1 — a staff member must never be able to escalate their own access). Enforced by
/// PermissionCatalogue.OfficeAdminOnly in PermissionChecker, not by the attributes below alone.
/// Invite is the one dual-mode action: a SuperAdmin may invite into any office (the "first
/// OfficeAdmin" case, BUSINESS_REQUIREMENTS.md §12.3); everything else here is scoped to the
/// caller's own office, same as every other office-review controller in this app.</summary>
[Route("api/office-users")]
public class OfficeUsersController(IOfficeUserService service, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpPost("invite")]
    [RequiresPermission("officeusers.invite")]
    public async Task<IActionResult> Invite([FromBody] InviteOfficeStaffDto dto, CancellationToken ct)
        => Respond(await service.InviteAsync(RequireUserId(), currentUser.IsSuperAdmin, currentUser.OfficeId, dto, ct, RequestOrigin()));

    [HttpGet]
    [RequiresPermission("officeusers.view")]
    public async Task<IActionResult> List(CancellationToken ct)
        => Respond(await service.ListAsync(RequireOfficeId(), RequireUserId(), ct));

    /// <summary>2026-12-15: "دعوات مستنية" — invites not accepted yet, with resend/cancel.</summary>
    [HttpGet("invites")]
    [RequiresPermission("officeusers.view")]
    public async Task<IActionResult> ListInvites(CancellationToken ct)
        => Respond(await service.ListPendingInvitesAsync(RequireOfficeId(), RequireUserId(), ct));

    [HttpPost("invites/{id:guid}/resend")]
    [RequiresPermission("officeusers.invite")]
    public async Task<IActionResult> ResendInvite(Guid id, CancellationToken ct)
        => Respond(await service.ResendInviteAsync(RequireOfficeId(), RequireUserId(), id, ct, RequestOrigin()));

    [HttpDelete("invites/{id:guid}")]
    [RequiresPermission("officeusers.invite")]
    public async Task<IActionResult> CancelInvite(Guid id, CancellationToken ct)
        => Respond(await service.CancelInviteAsync(RequireOfficeId(), RequireUserId(), id, ct));

    /// <summary>Role templates (name, duties, permissions) + every grantable permission with its
    /// Arabic label — read by the staff-permissions screen and the invite form.</summary>
    [HttpGet("catalogue")]
    [RequiresPermission("officeusers.view")]
    public IActionResult Catalogue() => Respond(Tawzeef.Application.Common.ServiceResult<OfficePermissionCatalogueDto>.Success(service.GetCatalogue()));

    /// <summary>"صلاحياتي" — any active office member, about themselves only.</summary>
    [HttpGet("me/permissions")]
    [RequiresPermission("officeuserprofile.view")]
    public async Task<IActionResult> MyPermissions(CancellationToken ct)
        => Respond(await service.GetMyPermissionsAsync(RequireOfficeId(), RequireUserId(), ct));

    [HttpPut("{id:guid}/permissions")]
    [RequiresPermission("officeusers.edit")]
    public async Task<IActionResult> UpdatePermissions(Guid id, [FromBody] UpdateOfficeUserPermissionsDto dto, CancellationToken ct)
        => Respond(await service.UpdatePermissionsAsync(RequireOfficeId(), RequireUserId(), id, dto, ct));

    [HttpDelete("{id:guid}")]
    [RequiresPermission("officeusers.deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        => Respond(await service.DeactivateAsync(RequireOfficeId(), RequireUserId(), id, ct));

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
    private Guid RequireOfficeId() => currentUser.OfficeId ?? throw new UnauthorizedAccessException();

    /// <summary>The site the admin is using, for the invite link when App:FrontendBaseUrl isn't
    /// configured: the browser's Origin header (correct behind Cloudflare/IIS, where the scheme the
    /// app sees may be http), else this request's own scheme + host.</summary>
    private string RequestOrigin()
    {
        var origin = Request.Headers.Origin.ToString();
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            return uri.GetLeftPart(UriPartial.Authority);
        return $"{Request.Scheme}://{Request.Host}";
    }
}

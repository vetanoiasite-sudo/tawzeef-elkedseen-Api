using Microsoft.AspNetCore.Identity;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Notifications;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.Notifications;

public class NotificationService(
    IUnitOfWork uow, UserManager<ApplicationUser> userManager, IEmailSender emailSender) : INotificationService
{
    public async Task<ServiceResult<PagedResult<NotificationDto>>> ListMineAsync(Guid userId, NotificationQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 100 ? query.PageSize : 20;

        var page = await uow.Repository<Notification>().PageAsync(
            pageIndex, pageSize,
            n => n.RecipientUserId == userId && (!query.UnreadOnly || n.ReadAt == null),
            orderBy: n => n.CreatedAt, descending: true, ct: ct);

        return ServiceResult<PagedResult<NotificationDto>>.Success(new PagedResult<NotificationDto>
        {
            Items = page.Items.Select(n => n.ToDto()).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult> MarkReadAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var notification = await uow.Repository<Notification>().FindAsync(n => n.Id == id && n.RecipientUserId == userId, ct: ct);
        if (notification is null) return ServiceResult.NotFound("الإشعار ده مش موجود.");

        if (notification.ReadAt is null)
        {
            notification.ReadAt = DateTime.UtcNow;
            uow.Repository<Notification>().Update(notification);
            await uow.SaveChangesAsync(ct);
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> MarkAllReadAsync(Guid userId, CancellationToken ct = default)
    {
        var unread = await uow.Repository<Notification>().ListAsync(n => n.RecipientUserId == userId && n.ReadAt == null, ct: ct);
        var now = DateTime.UtcNow;
        foreach (var notification in unread)
        {
            notification.ReadAt = now;
            uow.Repository<Notification>().Update(notification);
        }
        if (unread.Count > 0) await uow.SaveChangesAsync(ct);

        return ServiceResult.Success();
    }

    public async Task CreateAsync(
        Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        await CreateOneAsync(officeId, recipientUserId, eventType, message, relatedType, relatedId, ct);

        // Confirmed 2026-12-08: what the company owner gets, the company's staff get too — except
        // news about the company's own profile/documents/cooperation, which staff can't see.
        if (!OwnerOnlyEmployerEvents.Any(eventType.StartsWith))
        {
            var employer = await uow.Repository<Employer>().FindAsync(e => e.UserId == recipientUserId, ct: ct);
            if (employer is not null)
            {
                var staff = await uow.Repository<EmployerMember>().ListAsync(
                    m => m.EmployerId == employer.Id && m.Status == EmployerMemberStatus.Active, ct: ct);
                foreach (var member in staff)
                    await CreateOneAsync(officeId, member.UserId, eventType, message, relatedType, relatedId, ct);
                return;
            }
        }

        // Confirmed 2026-12-08: a worker registered by office data entry can't read — everything
        // sent to them also goes (in-app + email) to the staff member who registered them and to
        // every data-entry staff member of that office (not مدير الخدمة), prefixed with the
        // worker's name.
        var worker = await uow.Repository<JobSeekerProfile>().FindAsync(
            p => p.UserId == recipientUserId && p.EnteredByOfficeId != null, ct: ct);
        if (worker is null) return;

        var staffIds = (await ListOfficeMembersWithPermissionAsync(worker.EnteredByOfficeId!.Value, ["dataentry.edit"], ct, includeFullAccess: false)).ToList();
        if (worker.EnteredByUserId is { } enteredBy && !staffIds.Contains(enteredBy)
            && await uow.Repository<UserOfficeMembership>().AnyAsync(
                m => m.UserId == enteredBy && m.OfficeId == worker.EnteredByOfficeId && m.MembershipStatus == MembershipStatus.Active, ct))
            staffIds.Add(enteredBy);

        foreach (var staffId in staffIds)
            await CreateOneAsync(worker.EnteredByOfficeId, staffId, "DataEntry." + eventType,
                $"[العامل: {worker.FullName}] {message}", nameof(JobSeekerProfile), worker.Id, ct);
    }

    public Task NotifyDirectAsync(
        Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
        => CreateOneAsync(officeId, recipientUserId, eventType, message, relatedType, relatedId, ct);

    private static readonly string[] OwnerOnlyEmployerEvents = ["EmployerProfile.", "EmployerDocument.", "EmployerCooperation."];

    /// <summary>Document results added in this request whose email is held (HeldNotificationEmails) —
    /// not in the database yet, so a profile decision in the same request finds them here.</summary>
    private readonly List<Notification> _heldThisRequest = [];

    private async Task CreateOneAsync(
        Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType, Guid? relatedId, CancellationToken ct)
    {
        var held = HeldNotificationEmails.IsHeld(eventType);
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            RecipientUserId = recipientUserId,
            EventType = eventType,
            // Safety cap (2026-12-03): a notification must never be the reason the action that
            // triggered it fails — the stored copy is trimmed, the email below still gets it all.
            Message = message.Length <= Notification.MessageMaxLength
                ? message
                : message[..(Notification.MessageMaxLength - 1)] + "…",
            RelatedType = relatedType,
            RelatedId = relatedId,
            DeliveryStatus = held ? NotificationDeliveryStatus.Pending : null,
        };
        await uow.Repository<Notification>().AddAsync(notification, ct);

        // 2026-12-16: a document result's email waits for the rest (HeldNotificationEmails).
        if (held)
        {
            _heldThisRequest.Add(notification);
            return;
        }

        // Added 2026-11-23: every in-app notification also goes out by email, so the user finds
        // out about a change to their account even if they never open the app.
        var body = message;
        if (HeldNotificationEmails.ClosesReview(eventType))
        {
            var heldInDb = await uow.Repository<Notification>().ListAsync(
                n => n.RecipientUserId == recipientUserId && n.DeliveryStatus == NotificationDeliveryStatus.Pending, ct: ct);
            var heldHere = _heldThisRequest.Where(n => n.RecipientUserId == recipientUserId).ToList();
            var all = heldInDb.Concat(heldHere).DistinctBy(n => n.Id).ToList();
            if (all.Count > 0)
            {
                body += "\n\nنتيجة مراجعة المستندات:\n" + await HeldNotificationEmails.BuildListAsync(uow, all, ct);
                foreach (var n in heldInDb)
                {
                    n.DeliveryStatus = NotificationDeliveryStatus.Sent;
                    uow.Repository<Notification>().Update(n);
                }
                foreach (var n in heldHere) n.DeliveryStatus = NotificationDeliveryStatus.Sent;
            }
        }

        var recipient = await userManager.FindByIdAsync(recipientUserId.ToString());
        if (!string.IsNullOrWhiteSpace(recipient?.Email))
            await emailSender.SendAsync(recipient.Email, NotificationEmailSubjects.For(eventType), body, ct);
    }

    public async Task CreateForOfficeAdminsAsync(
        Guid officeId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        var admins = await uow.Repository<UserOfficeMembership>().ListAsync(
            m => m.OfficeId == officeId && m.Role == OfficeRole.OfficeAdmin && m.MembershipStatus == MembershipStatus.Active, ct: ct);

        foreach (var admin in admins)
            await CreateAsync(officeId, admin.UserId, eventType, message, relatedType, relatedId, ct);
    }

    public async Task CreateForOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, string eventType, string message,
        string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        foreach (var userId in await ListOfficeMembersWithPermissionAsync(officeId, anyOfPermissionCodes, ct))
            await CreateAsync(officeId, userId, eventType, message, relatedType, relatedId, ct);
    }

    public async Task<IReadOnlyList<Guid>> ListOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, CancellationToken ct = default, bool includeFullAccess = true)
    {
        // 2026-12-08: office notifications go only to the staff whose role covers the event
        // (EffectivePermissions — مدير الخدمة holds everything, so always included), instead of
        // every member: أبونا or a data-entry clerk shouldn't get every review alert.
        var members = await uow.Repository<UserOfficeMembership>().ListAsync(
            m => m.OfficeId == officeId && m.MembershipStatus == MembershipStatus.Active, ct: ct);
        if (members.Count == 0) return [];

        var ids = members.Select(m => m.Id).ToList();
        var templates = (await uow.Repository<StaffRoleAssignment>().ListAsync(a => ids.Contains(a.UserOfficeMembershipId), ct: ct))
            .ToLookup(a => a.UserOfficeMembershipId, a => a.TemplateCode);
        var grants = (await uow.Repository<StaffPermissionGrant>().ListAsync(g => ids.Contains(g.UserOfficeMembershipId), ct: ct))
            .ToLookup(g => g.UserOfficeMembershipId, g => g.PermissionCode);

        return members
            .Where(m => includeFullAccess || !m.Role.IsFullAccess())
            .Where(m => EffectivePermissions.Compute(m.Role, templates[m.Id], grants[m.Id]).Overlaps(anyOfPermissionCodes))
            .Select(m => m.UserId)
            .Distinct()
            .ToList();
    }
}

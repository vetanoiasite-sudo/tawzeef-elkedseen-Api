using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;

namespace Tawzeef.Application.Features.Notifications;

/// <summary>API_DOCUMENTATION.md §3.11's controller-facing surface, plus the creation helpers other
/// Application services call directly (never through HTTP) to raise a notification —
/// BUSINESS_REQUIREMENTS.md §13's "keep notification generation separate from the delivery
/// provider". The creation methods only stage the row (no SaveChangesAsync of their own); the
/// calling service's own save persists it in the same commit as whatever triggered it.</summary>
public interface INotificationService
{
    Task<ServiceResult<PagedResult<NotificationDto>>> ListMineAsync(Guid userId, NotificationQueryDto query, CancellationToken ct = default);
    Task<ServiceResult> MarkReadAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<ServiceResult> MarkAllReadAsync(Guid userId, CancellationToken ct = default);

    Task CreateAsync(Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default);

    /// <summary>One notification to exactly this user — no copies to company staff or to a data-entry
    /// worker's staff. For broadcasts to many people (El-Kedseen's new-course announcement,
    /// 2026-12-10), where those copies would repeat the same news once per recipient.</summary>
    Task NotifyDirectAsync(Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default);

    /// <summary>One notification per active OfficeAdmin of the office — OfficeStaff are never
    /// included, since they may not even have been granted the relevant action.</summary>
    Task CreateForOfficeAdminsAsync(Guid officeId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default);

    /// <summary>One notification per active office member holding any of the given permissions
    /// (EffectivePermissions — مدير الخدمة always included). Replaced the unfiltered
    /// "every member" helper on 2026-12-08, the role-based pass that one was waiting for.</summary>
    Task CreateForOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, string eventType, string message,
        string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default);

    /// <summary>The user ids behind CreateForOfficeMembersWithPermissionAsync. includeFullAccess:
    /// false leaves out مدير الخدمة (who holds every code) — for things meant only for the staff
    /// actually assigned to the work, like a data-entry worker's mail.</summary>
    Task<IReadOnlyList<Guid>> ListOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, CancellationToken ct = default, bool includeFullAccess = true);
}

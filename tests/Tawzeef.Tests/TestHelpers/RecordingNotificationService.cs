using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Common;

namespace Tawzeef.Tests.TestHelpers;

/// <summary>Records every "notify the office admins" call instead of touching the database, so a
/// test can assert exactly how many times (and for which subject) a notification fired — the
/// thing ComplaintReviewService.TriageAsync's 3-strike alert behavior actually needs verifying.
/// The read-side methods are never called by the services under test here.</summary>
public class RecordingNotificationService : INotificationService
{
    public List<(Guid OfficeId, string EventType, string Message, Guid? RelatedId)> OfficeAdminCalls { get; } = [];
    public List<(Guid? OfficeId, Guid RecipientUserId, string EventType, string Message, Guid? RelatedId)> UserCalls { get; } = [];

    public Task<ServiceResult<PagedResult<NotificationDto>>> ListMineAsync(Guid userId, NotificationQueryDto query, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<ServiceResult> MarkReadAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<ServiceResult> MarkAllReadAsync(Guid userId, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task CreateAsync(Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        UserCalls.Add((officeId, recipientUserId, eventType, message, relatedId));
        return Task.CompletedTask;
    }

    public Task NotifyDirectAsync(Guid? officeId, Guid recipientUserId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        UserCalls.Add((officeId, recipientUserId, eventType, message, relatedId));
        return Task.CompletedTask;
    }

    public Task CreateForOfficeAdminsAsync(Guid officeId, string eventType, string message, string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        OfficeAdminCalls.Add((officeId, eventType, message, relatedId));
        return Task.CompletedTask;
    }

    public List<(Guid OfficeId, IReadOnlyCollection<string> Codes, string EventType)> OfficePermissionCalls { get; } = [];

    public Task CreateForOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, string eventType, string message,
        string? relatedType = null, Guid? relatedId = null, CancellationToken ct = default)
    {
        OfficePermissionCalls.Add((officeId, anyOfPermissionCodes, eventType));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> ListOfficeMembersWithPermissionAsync(
        Guid officeId, IReadOnlyCollection<string> anyOfPermissionCodes, CancellationToken ct = default, bool includeFullAccess = true) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);
}

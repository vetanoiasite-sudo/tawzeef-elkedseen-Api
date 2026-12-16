using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Notifications;

/// <summary>Confirmed 2026-12-16: document review results reach the seeker as one email.</summary>
public class HeldNotificationEmailsTests
{
    private static (AppDbContext Context, UnitOfWork Uow, NotificationService Service, RecordingEmailSender Email, Guid UserId) Arrange()
    {
        var context = InMemoryDbContextFactory.Create();
        var user = TestIdentity.AddUser(context, "باحث", "seeker@example.com");
        context.SaveChanges();
        var uow = new UnitOfWork(context);
        var email = new RecordingEmailSender();
        return (context, uow, new NotificationService(uow, TestIdentity.UserManager(context), email), email, user.Id);
    }

    [Fact]
    public async Task DocumentResults_ShowInAppAtOnce_AndLeaveAsOneEmailWhenTheOfficeStops()
    {
        var (context, uow, service, email, userId) = Arrange();
        var officeId = Guid.NewGuid();

        await service.CreateAsync(officeId, userId, "JobSeekerDocument.Approved", "مستند \"البطاقة\" في ملفك اتوافق عليه.", nameof(JobSeekerDocument), Guid.NewGuid());
        await service.CreateAsync(officeId, userId, "JobSeekerDocument.Rejected", "مستند \"الفيش\" اترفض — السبب: مش واضح", nameof(JobSeekerDocument), Guid.NewGuid());
        await uow.SaveChangesAsync();

        Assert.Equal(2, context.Notifications.Count());
        Assert.Empty(email.Sent);

        // Still reviewing — nothing goes out yet.
        Assert.Equal(0, await HeldNotificationEmails.SendDueAsync(uow, TestIdentity.UserManager(context), email, DateTime.UtcNow, default));
        Assert.Empty(email.Sent);

        var later = DateTime.UtcNow + HeldNotificationEmails.QuietPeriod + TimeSpan.FromMinutes(1);
        Assert.Equal(1, await HeldNotificationEmails.SendDueAsync(uow, TestIdentity.UserManager(context), email, later, default));
        var sent = Assert.Single(email.Sent);
        Assert.Equal("seeker@example.com", sent.To);
        Assert.Contains("البطاقة", sent.Body);
        Assert.Contains("الفيش", sent.Body);
        Assert.Contains("ترفعه تاني", sent.Body);
        Assert.All(context.Notifications, n => Assert.Equal(NotificationDeliveryStatus.Sent, n.DeliveryStatus));

        // Sent once only.
        Assert.Equal(0, await HeldNotificationEmails.SendDueAsync(uow, TestIdentity.UserManager(context), email, later, default));
        Assert.Single(email.Sent);
    }

    [Fact]
    public async Task ProfileApproved_TakesTheHeldResultsInTheSameEmail()
    {
        var (context, uow, service, email, userId) = Arrange();
        var officeId = Guid.NewGuid();

        await service.CreateAsync(officeId, userId, "JobSeekerDocument.Approved", "مستند \"البطاقة\" في ملفك اتوافق عليه.", nameof(JobSeekerDocument), Guid.NewGuid());
        await uow.SaveChangesAsync();
        // The last document and the profile approval happen in one request (not saved in between).
        await service.CreateAsync(officeId, userId, "JobSeekerDocument.Approved", "مستند \"المؤهل\" في ملفك اتوافق عليه.", nameof(JobSeekerDocument), Guid.NewGuid());
        await service.CreateAsync(officeId, userId, "JobSeekerProfile.Approved", "ملفك اتوافق عليه بالكامل.", nameof(JobSeekerProfile), Guid.NewGuid());
        await uow.SaveChangesAsync();

        var sent = Assert.Single(email.Sent);
        Assert.Contains("ملفك اتوافق عليه بالكامل", sent.Body);
        Assert.Contains("البطاقة", sent.Body);
        Assert.Contains("المؤهل", sent.Body);

        var later = DateTime.UtcNow + HeldNotificationEmails.QuietPeriod + TimeSpan.FromMinutes(1);
        Assert.Equal(0, await HeldNotificationEmails.SendDueAsync(uow, TestIdentity.UserManager(context), email, later, default));
        Assert.Single(email.Sent);
    }

    [Fact]
    public async Task SameDocumentReviewedTwice_OnlyItsLastDecisionIsListed()
    {
        var (context, uow, service, email, userId) = Arrange();
        var documentId = Guid.NewGuid();

        await service.CreateAsync(Guid.NewGuid(), userId, "JobSeekerDocument.Rejected", "مستند \"البطاقة\" اترفض — السبب: غلط", nameof(JobSeekerDocument), documentId);
        await service.CreateAsync(Guid.NewGuid(), userId, "JobSeekerDocument.Approved", "مستند \"البطاقة\" في ملفك اتوافق عليه.", nameof(JobSeekerDocument), documentId);
        await uow.SaveChangesAsync();

        var later = DateTime.UtcNow + HeldNotificationEmails.QuietPeriod + TimeSpan.FromMinutes(1);
        await HeldNotificationEmails.SendDueAsync(uow, TestIdentity.UserManager(context), email, later, default);

        var sent = Assert.Single(email.Sent);
        Assert.Contains("اتوافق عليه", sent.Body);
        Assert.DoesNotContain("اترفض", sent.Body);
    }
}

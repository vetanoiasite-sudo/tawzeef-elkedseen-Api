using Tawzeef.Application.Features.Notifications;

namespace Tawzeef.Tests.Features.Notifications;

/// <summary>2026-12-15 (product owner): the email subject says what the notification is about.</summary>
public class NotificationEmailSubjectsTests
{
    [Theory]
    [InlineData("Interview.Scheduled", "ميعاد مقابلة")]
    [InlineData("Interview.ReminderDayBefore", "تنبيه: ميعاد مقابلة بكرة")]
    [InlineData("Interview.ResultReminder", "تنبيه: سجّل نتيجة المقابلة")]
    [InlineData("JobSeekerDocument.Approved", "مستند اتوافق عليه")]
    [InlineData("DataEntry.JobSeekerDocument.Approved", "عامل داتا إنتري: مستند اتوافق عليه")]
    [InlineData("DataEntry.Something.New", "تحديث على عامل داتا إنتري")]
    [InlineData("Something.Unknown", "إشعار من توظيف")]
    public void Subject_DependsOnTheEvent(string eventType, string expected)
        => Assert.Equal(expected, NotificationEmailSubjects.For(eventType));
}

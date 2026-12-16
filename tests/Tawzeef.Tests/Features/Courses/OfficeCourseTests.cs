using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Courses;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Courses;

/// <summary>El-Kedseen 2026-12-10: the office's public courses.</summary>
public class OfficeCourseTests
{
    private static async Task<(UnitOfWork Uow, OfficeCourseService Service, Guid OfficeId)> ArrangeAsync(AppDbContext context)
    {
        var uow = new UnitOfWork(context);
        var office = new EmploymentOffice { Id = Guid.NewGuid(), Name = "Kedseen", Code = "K" };
        await uow.Repository<EmploymentOffice>().AddAsync(office);
        await uow.SaveChangesAsync();
        return (uow, new OfficeCourseService(uow, new FakeFileStorage(), new ConfigurationBuilder().Build()), office.Id);
    }

    private static SaveOfficeCourseDto Course(string title, string? phone = "01000000000", DateOnly? start = null, DateOnly? end = null) => new()
    {
        Title = title,
        Mode = OfficeCourseMode.Online,
        ContactPhone = phone,
        StartDate = start,
        EndDate = end,
    };

    [Fact]
    public async Task Draft_IsHidden_PublishNeedsAWayToRegister_ThenItIsPublic()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId) = await ArrangeAsync(context);

        var draft = (await service.CreateAsync(officeId, Course("إكسيل للمبتدئين", phone: null))).Data!;
        Assert.Equal("Draft", draft.Status);
        Assert.Empty((await service.ListPublicAsync(new OfficeCourseQueryDto())).Data!.Items);
        Assert.False((await service.GetPublicAsync(draft.Id)).IsSuccess);

        Assert.False((await service.PublishAsync(officeId, draft.Id)).IsSuccess); // no phone, no link

        var withLink = Course("إكسيل للمبتدئين", phone: null);
        withLink.RegistrationUrl = "https://forms.gle/abc";
        Assert.True((await service.UpdateAsync(officeId, draft.Id, withLink)).IsSuccess);
        var published = await service.PublishAsync(officeId, draft.Id);
        Assert.True(published.IsSuccess);
        Assert.Equal("Open", published.Data!.PublicState);

        var list = (await service.ListPublicAsync(new OfficeCourseQueryDto())).Data!;
        Assert.Equal(draft.Id, Assert.Single(list.Items).Id);
    }

    [Fact]
    public async Task RegistrationLink_MustBeAWebLink()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId) = await ArrangeAsync(context);
        var dto = Course("كورس");
        dto.RegistrationUrl = "javascript:alert(1)";
        Assert.False((await service.CreateAsync(officeId, dto)).IsSuccess);
    }

    [Fact]
    public async Task EndedCourses_LeaveTheListUnlessAsked_AndUpcomingComeFirst()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId) = await ArrangeAsync(context);
        var today = DateOnly.FromDateTime(EgyptTime.Now);

        async Task<Guid> PublishedAsync(string title, DateOnly? start, DateOnly? end)
        {
            var id = (await service.CreateAsync(officeId, Course(title, start: start, end: end))).Data!.Id;
            await service.PublishAsync(officeId, id);
            return id;
        }

        var ended = await PublishedAsync("خلص", today.AddDays(-30), today.AddDays(-10));
        var later = await PublishedAsync("بعدين", today.AddDays(20), today.AddDays(30));
        var soon = await PublishedAsync("قريب", today.AddDays(3), today.AddDays(5));

        var current = (await service.ListPublicAsync(new OfficeCourseQueryDto())).Data!.Items;
        Assert.Equal([soon, later], current.Select(c => c.Id));

        var all = (await service.ListPublicAsync(new OfficeCourseQueryDto { IncludeEnded = true })).Data!.Items;
        Assert.Equal(ended, all.Last().Id);
        Assert.Equal("Ended", all.Last().PublicState);
    }

    [Fact]
    public async Task Announcement_GoesToApprovedJobSeekersOnce()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (uow, service, officeId) = await ArrangeAsync(context);

        var approved = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "متوافق", NationalId = "1", MobileNumber = "1" };
        var draftSeeker = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "مسودة", NationalId = "2", MobileNumber = "2" };
        await uow.Repository<JobSeekerProfile>().AddRangeAsync([approved, draftSeeker]);
        await uow.Repository<JobSeekerOfficeApplication>().AddRangeAsync([
            new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = approved.Id, ReviewStatus = JobSeekerReviewStatus.Approved },
            new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = draftSeeker.Id, ReviewStatus = JobSeekerReviewStatus.Draft },
        ]);
        await uow.SaveChangesAsync();

        var id = (await service.CreateAsync(officeId, Course("لغة إنجليزي"))).Data!.Id;
        var notifications = new RecordingNotificationService();

        await CourseAnnouncements.RunAsync(uow, notifications, default); // still a draft
        Assert.Empty(notifications.UserCalls);

        await service.PublishAsync(officeId, id);
        await CourseAnnouncements.RunAsync(uow, notifications, default);
        await service.UnpublishAsync(officeId, id);
        await service.PublishAsync(officeId, id);
        await CourseAnnouncements.RunAsync(uow, notifications, default);

        var call = Assert.Single(notifications.UserCalls);
        Assert.Equal((approved.UserId, "OfficeCourse.Published", id), (call.RecipientUserId, call.EventType, call.RelatedId));
    }

    [Fact]
    public async Task CourseWithMoney_CantBeDeleted_ButCanBeCancelled()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (uow, service, officeId) = await ArrangeAsync(context);
        var id = (await service.CreateAsync(officeId, Course("محاسبة"))).Data!.Id;
        var payments = new OfficeCoursePaymentService(uow, new FakeFileStorage(), new ConfigurationBuilder().Build());
        var paid = (await payments.RecordAsync(officeId, id, Guid.NewGuid(),
            new RecordOfficeCoursePaymentDto { PayerName = "مينا", Amount = 300 }, null, null, null, 0)).Data!;

        var delete = await service.DeleteAsync(officeId, id);
        Assert.Equal(ResultError.Conflict, delete.Error);
        Assert.True((await service.CancelAsync(officeId, id)).IsSuccess);
        Assert.True((await payments.ListAsync(officeId, id)).IsSuccess); // its money page still opens

        // A wrong entry removed -> no money left -> the course can go.
        await payments.DeleteAsync(officeId, id, paid.Items.Single().Id);
        Assert.True((await service.DeleteAsync(officeId, id)).IsSuccess);
    }

    [Fact]
    public async Task Images_OnlyPictures_AndTheCoverComesFirst()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId) = await ArrangeAsync(context);
        var id = (await service.CreateAsync(officeId, Course("تصوير"))).Data!.Id;

        Assert.False((await service.AddImageAsync(officeId, id, new MemoryStream([1]), "a.pdf", "application/pdf", 1)).IsSuccess);
        await service.AddImageAsync(officeId, id, new MemoryStream([1]), "a.png", "image/png", 1);
        var two = (await service.AddImageAsync(officeId, id, new MemoryStream([1]), "b.jpg", "image/jpeg", 1)).Data!;
        var second = two.Images[1].Id;

        var reordered = (await service.SetCoverAsync(officeId, id, second)).Data!;
        Assert.Equal(second, reordered.Images[0].Id);
        Assert.Equal(reordered.Images[0].Url, reordered.CoverImageUrl);
    }
}

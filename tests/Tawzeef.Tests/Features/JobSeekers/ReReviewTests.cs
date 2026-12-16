using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobSeekers;

/// <summary>Confirmed 2026-12-16 (product owner): adding, editing or deleting an experience, a
/// language or a course sends an approved job seeker back to the office's review, like a profile
/// edit — before, the office never saw those changes.</summary>
public class ReReviewTests
{
    private sealed record Setup(UnitOfWork Uow, JobSeekerProfile Seeker, JobSeekerOfficeApplication Application, RecordingNotificationService Notifications);

    private static async Task<Setup> ArrangeAsync(AppDbContext context, JobSeekerReviewStatus status = JobSeekerReviewStatus.Approved)
    {
        var uow = new UnitOfWork(context);
        var seeker = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "مريم", MobileNumber = "01000000003" };
        var application = new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = Guid.NewGuid(), JobSeekerId = seeker.Id, ReviewStatus = status };
        await uow.Repository<JobSeekerProfile>().AddAsync(seeker);
        await uow.Repository<JobSeekerOfficeApplication>().AddAsync(application);
        await uow.SaveChangesAsync();
        return new Setup(uow, seeker, application, new RecordingNotificationService());
    }

    private static async Task<JobSeekerReviewStatus> StatusAsync(Setup s) =>
        (await s.Uow.Repository<JobSeekerOfficeApplication>().GetByIdAsync(s.Application.Id))!.ReviewStatus;

    private static async Task ApproveAgainAsync(Setup s)
    {
        s.Application.ReviewStatus = JobSeekerReviewStatus.Approved;
        s.Uow.Repository<JobSeekerOfficeApplication>().Update(s.Application);
        await s.Uow.SaveChangesAsync();
    }

    [Fact]
    public async Task Experience_AddEditDelete_EachSendsAnApprovedSeekerBackToReview()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await ArrangeAsync(context);
        var service = new JobSeekerExperienceService(s.Uow, s.Notifications);
        var dto = new CreateJobSeekerExperienceDto { CompanyName = "شركة", JobTitle = "محاسبة", StartDate = new DateOnly(2022, 1, 1) };

        var created = await service.CreateAsync(s.Seeker.UserId, dto);
        Assert.Equal(JobSeekerReviewStatus.UnderReview, await StatusAsync(s));

        await ApproveAgainAsync(s);
        await service.UpdateAsync(s.Seeker.UserId, created.Data!.Id, new UpdateJobSeekerExperienceDto { CompanyName = "شركة", JobTitle = "محاسبة أولى", StartDate = new DateOnly(2022, 1, 1) });
        Assert.Equal(JobSeekerReviewStatus.UnderReview, await StatusAsync(s));

        await ApproveAgainAsync(s);
        await service.DeleteAsync(s.Seeker.UserId, created.Data.Id);
        Assert.Equal(JobSeekerReviewStatus.UnderReview, await StatusAsync(s));

        Assert.Equal(3, s.Notifications.OfficePermissionCalls.Count(c => c.Item3 == "JobSeeker.ReSubmitted"));
    }

    [Fact]
    public async Task LanguageAndCourse_SendAnApprovedSeekerBackToReview()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await ArrangeAsync(context);

        await new JobSeekerLanguageService(s.Uow, s.Notifications).CreateAsync(s.Seeker.UserId, new CreateJobSeekerLanguageDto { LanguageCode = LanguageCode.English });
        Assert.Equal(JobSeekerReviewStatus.UnderReview, await StatusAsync(s));

        await ApproveAgainAsync(s);
        var courses = new JobSeekerCourseService(s.Uow, new FakeFileStorage(), new ConfigurationBuilder().Build(), s.Notifications);
        await courses.CreateAsync(s.Seeker.UserId, new CreateJobSeekerCourseDto { Title = "إكسل", Institution = "مركز", AchievedYear = 2024 });
        Assert.Equal(JobSeekerReviewStatus.UnderReview, await StatusAsync(s));
    }

    [Fact]
    public async Task NotYetApproved_StaysAsItIs_AndTheOfficeIsNotPinged()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await ArrangeAsync(context, JobSeekerReviewStatus.Submitted);

        await new JobSeekerExperienceService(s.Uow, s.Notifications).CreateAsync(s.Seeker.UserId,
            new CreateJobSeekerExperienceDto { CompanyName = "شركة", JobTitle = "محاسبة", StartDate = new DateOnly(2022, 1, 1) });

        Assert.Equal(JobSeekerReviewStatus.Submitted, await StatusAsync(s));
        Assert.Empty(s.Notifications.OfficePermissionCalls);
    }
}

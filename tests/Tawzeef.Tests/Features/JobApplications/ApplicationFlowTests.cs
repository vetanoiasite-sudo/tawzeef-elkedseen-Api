using Tawzeef.Application.Features.Interviews;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.Interviews;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobApplications;

/// <summary>Confirmed 2026-12-09 (product owner): one step-by-step flow per applicant —
/// new → interview (or reject) → after the interview: hired (by the company directly) / rejected /
/// didn't attend. Every "no" reaches the seeker gently without the reason; all of it needs the
/// ad's payment.</summary>
public class ApplicationFlowTests
{
    private sealed record Scenario(UnitOfWork Uow, Guid OfficeId, Employer Employer, JobAdvertisement Ad, JobSeekerProfile Seeker,
        JobApplication Application, RecordingNotificationService Notifications)
    {
        public ApplicationFlowService Flow => new(Uow, Notifications);
    }

    private static async Task<Scenario> BuildAsync(AppDbContext context, bool paid = true)
    {
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var employer = new Employer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LegalName = "Acme", DisplayName = "Acme" };
        var ad = new JobAdvertisement { Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id, Title = "Chef", Status = JobAdvertisementStatus.Published };
        var seeker = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "Ali", MobileNumber = "01000000003" };
        var application = new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = seeker.Id };
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.Repository<JobSeekerProfile>().AddAsync(seeker);
        await uow.Repository<JobApplication>().AddAsync(application);
        await uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
        {
            Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = seeker.Id, ReviewStatus = JobSeekerReviewStatus.Approved,
        });
        if (paid)
            await uow.Repository<AdvertisementPayment>().AddAsync(new AdvertisementPayment
            {
                Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id, JobAdvertisementId = ad.Id,
                Amount = 120, PaymentStatus = PaymentStatus.Paid, PaidAt = DateTime.UtcNow, RecordedBy = Guid.NewGuid(),
            });
        await uow.SaveChangesAsync();
        return new Scenario(uow, officeId, employer, ad, seeker, application, new RecordingNotificationService());
    }

    private static SetInterviewDto Tomorrow(string place = "مقر الشركة") => new() { ScheduledAt = DateTime.UtcNow.AddDays(1), LocationOrMeetingDetails = place };

    /// <summary>2026-12-15: a result can only be recorded once the interview time has passed.</summary>
    private static async Task PassTheInterviewTimeAsync(Scenario s)
    {
        var interview = (await s.Uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == s.Application.Id && i.IsActive))!;
        interview.ScheduledAt = DateTime.UtcNow.AddHours(-1);
        s.Uow.Repository<Interview>().Update(interview);
        await s.Uow.SaveChangesAsync();
    }

    [Fact]
    public async Task Result_CannotBeRecordedBeforeTheInterviewTime()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());

        var early = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id, new InterviewResultDto { Attended = false });
        await PassTheInterviewTimeAsync(s);
        var onTime = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id, new InterviewResultDto { Attended = false });

        Assert.False(early.IsSuccess);
        Assert.Contains("قبل ميعادها", string.Join(" ", early.ErrorMessages));
        Assert.True(onTime.IsSuccess);
    }

    private async Task<JobApplication> Reload(Scenario s) => (await s.Uow.Repository<JobApplication>().FindAsync(a => a.Id == s.Application.Id))!;

    [Fact]
    public async Task BeforePayment_NoStepCanBeTaken()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context, paid: false);

        var result = await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());

        Assert.Equal(Application.Common.ResultError.Forbidden, result.Error);
    }

    [Fact]
    public async Task Interview_IsBookedThenMoved_TheSeekerIsToldEachTime()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);

        var booked = await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        var moved = await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow("أونلاين"));

        Assert.True(booked.IsSuccess);
        Assert.Equal("ContactedInterviewScheduled", moved.Data!.Stage);
        Assert.Equal("أونلاين", moved.Data.Interview!.LocationOrMeetingDetails);
        Assert.Single(await s.Uow.Repository<Interview>().ListAsync(i => i.JobApplicationId == s.Application.Id));
        Assert.Equal(2, s.Notifications.UserCalls.Count(c => c.RecipientUserId == s.Seeker.UserId && c.EventType == "Interview.Scheduled"));
        Assert.Equal(JobSeekerApplicationStatus.ContactedInterviewScheduled, (await Reload(s)).JobSeekerFacingStatus);
    }

    [Fact]
    public async Task Reject_BeforeInterview_TellsTheSeekerGentlyWithoutTheReason()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);

        var result = await s.Flow.RejectAsync(s.Employer.UserId, s.Application.Id, new RejectApplicantDto { Reason = "NotSuitable", Notes = "خبرته قليلة" });

        Assert.Equal("ContactedRefused", result.Data!.Stage);
        var message = Assert.Single(s.Notifications.UserCalls, c => c.RecipientUserId == s.Seeker.UserId).Message;
        Assert.Contains("اختارت متقدمين تانيين", message);
        Assert.DoesNotContain("خبرته قليلة", message);
        Assert.Equal(JobSeekerApplicationStatus.ContactedNotSuitable, (await Reload(s)).JobSeekerFacingStatus);
    }

    [Fact]
    public async Task Accepted_HiresDirectly_StartsTheFollowUp_AndTellsSeekerAndOffice()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        await PassTheInterviewTimeAsync(s);
        var start = DateTime.UtcNow.Date.AddDays(3);

        var result = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id,
            new InterviewResultDto { Attended = true, Accepted = true, StartDate = start, Strengths = "ملتزم" });

        Assert.Equal("Hired", result.Data!.Stage);
        Assert.Equal("Completed", result.Data.Interview!.Status);
        Assert.Equal("ملتزم", result.Data.Report!.Strengths);
        Assert.Equal(start.AddMonths(1), result.Data.FollowUp!.DueAt);
        Assert.Equal(JobSeekerApplicationStatus.Hired, (await Reload(s)).JobSeekerFacingStatus);
        Assert.NotNull((await s.Uow.Repository<JobSeekerOfficeApplication>().FindAsync(a => a.JobSeekerId == s.Seeker.Id))!.EmployedAt);
        Assert.Contains(s.Notifications.UserCalls, c => c.RecipientUserId == s.Seeker.UserId && c.Message.Contains("مبروك"));
        Assert.Contains(s.Notifications.OfficePermissionCalls, c => c.EventType == "JobApplication.Hired");
    }

    [Fact]
    public async Task DidNotAttend_ThenANewInterviewCanBeBooked()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        await PassTheInterviewTimeAsync(s);

        var noShow = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id, new InterviewResultDto { Attended = false });
        var again = await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());

        Assert.Equal("DidNotAttendInterview", noShow.Data!.Stage);
        Assert.Equal("ContactedInterviewScheduled", again.Data!.Stage);
        Assert.Equal("Scheduled", again.Data.Interview!.Status);
        Assert.Single(await s.Uow.Repository<Interview>().ListAsync(i => i.JobApplicationId == s.Application.Id && i.IsActive));
    }

    [Fact]
    public async Task ResultNeedsABookedInterview_AndAcceptNeedsAStartDate()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);

        var noInterview = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id, new InterviewResultDto { Attended = false });
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        await PassTheInterviewTimeAsync(s);
        var noStart = await s.Flow.RecordInterviewResultAsync(s.Employer.UserId, s.Application.Id, new InterviewResultDto { Attended = true, Accepted = true });

        Assert.False(noInterview.IsSuccess);
        Assert.False(noStart.IsSuccess);
    }

    [Fact]
    public async Task Withdraw_CancelsTheBookedInterview_AndAHireCannotBeWithdrawn()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        var applications = new JobApplicationService(s.Uow, new FakeNotificationService());

        var withdrawn = await applications.WithdrawAsync(s.Seeker.UserId, s.Application.Id);

        Assert.True(withdrawn.IsSuccess);
        Assert.Equal(InterviewStatus.Cancelled, (await s.Uow.Repository<Interview>().FindAsync(i => i.JobApplicationId == s.Application.Id))!.Status);

        await using var context2 = InMemoryDbContextFactory.Create();
        var h = await BuildAsync(context2);
        await h.Flow.SetInterviewAsync(h.Employer.UserId, h.Application.Id, Tomorrow());
        await PassTheInterviewTimeAsync(h);
        await h.Flow.RecordInterviewResultAsync(h.Employer.UserId, h.Application.Id, new InterviewResultDto { Attended = true, Accepted = true, StartDate = DateTime.UtcNow.Date });
        var hiredWithdraw = await new JobApplicationService(h.Uow, new FakeNotificationService()).WithdrawAsync(h.Seeker.UserId, h.Application.Id);
        Assert.False(hiredWithdraw.IsSuccess);
    }

    [Fact]
    public async Task Withdraw_TellsTheCompany_AndSaysTheInterviewWasCancelled()
    {
        // 2026-12-16: the company used to get nothing — a booked interview vanished silently.
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        await s.Flow.SetInterviewAsync(s.Employer.UserId, s.Application.Id, Tomorrow());
        var notifications = new RecordingNotificationService();

        Assert.True((await new JobApplicationService(s.Uow, notifications).WithdrawAsync(s.Seeker.UserId, s.Application.Id)).IsSuccess);

        var call = Assert.Single(notifications.UserCalls);
        Assert.Equal((s.Employer.UserId, "JobApplication.Withdrawn"), (call.RecipientUserId, call.EventType));
        Assert.Contains("المقابلة اتلغت", call.Message);

        await using var context2 = InMemoryDbContextFactory.Create();
        var n = await BuildAsync(context2);
        var noInterview = new RecordingNotificationService();
        await new JobApplicationService(n.Uow, noInterview).WithdrawAsync(n.Seeker.UserId, n.Application.Id);
        var plain = Assert.Single(noInterview.UserCalls);
        Assert.Equal(n.Employer.UserId, plain.RecipientUserId);
        Assert.DoesNotContain("مقابلة", plain.Message);
    }

    [Fact]
    public async Task OldOutcomeEndpoint_CannotSetHired()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        var review = new ApplicantReviewService(s.Uow, new FakeFileStorage(), new FakeNotificationService());

        var result = await review.UpdateOutcomeAsync(s.Employer.UserId, s.Application.Id, new UpdateApplicationOutcomeDto { Outcome = EmployerApplicationOutcome.Hired });

        Assert.False(result.IsSuccess);
        Assert.Equal(EmployerApplicationOutcome.NotYetContacted, (await Reload(s)).EmployerFacingStatus);
    }
}

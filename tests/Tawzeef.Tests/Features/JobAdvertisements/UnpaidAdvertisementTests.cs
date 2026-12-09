using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobAdvertisements;

/// <summary>Confirmed 2026-12-09 (product owner): an approved ad that isn't paid within 3 days
/// stops (off the public list) with a warning a day before; the payment brings it back. Before the
/// payment the company can't record a contact result. Applicants are listed best match first.</summary>
public class UnpaidAdvertisementTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private static (Employer Employer, JobAdvertisement Ad) Build(Guid officeId, DateTime paymentDueAt)
    {
        var employer = new Employer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LegalName = "Acme", DisplayName = "Acme" };
        var ad = new JobAdvertisement
        {
            Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id, Title = "Chef",
            Status = JobAdvertisementStatus.Published, PublishedAt = paymentDueAt.AddDays(-3),
            ExpiresAt = paymentDueAt.AddDays(17), PaymentDueAt = paymentDueAt,
        };
        return (employer, ad);
    }

    private static AdvertisementPayment Paid(Guid officeId, JobAdvertisement ad) => new()
    {
        Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = ad.EmployerId, JobAdvertisementId = ad.Id,
        Amount = 200, PaymentStatus = PaymentStatus.Paid, PaidAt = Now, RecordedBy = Guid.NewGuid(),
    };

    [Fact]
    public async Task OverdueUnpaidAd_IsStopped_AndCompanyAndOfficeAreTold()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var (employer, ad) = Build(officeId, Now.AddMinutes(-1));
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.SaveChangesAsync();
        var notifications = new RecordingNotificationService();

        await UnpaidJobAdvertisements.RunAsync(uow, notifications, Now);

        var stored = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == ad.Id);
        Assert.Equal(JobAdvertisementStatus.ApprovedAwaitingPayment, stored!.Status);
        Assert.Equal(Now, stored.StoppedForNonPaymentAt);
        Assert.Contains(notifications.UserCalls, c => c.RecipientUserId == employer.UserId && c.EventType == "JobAdvertisement.StoppedUnpaid");
        Assert.Contains(notifications.OfficePermissionCalls, c => c.OfficeId == officeId && c.EventType == "JobAdvertisement.StoppedUnpaid");
    }

    [Fact]
    public async Task OverduePaidAd_StaysPublished()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var (employer, ad) = Build(officeId, Now.AddDays(-1));
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.Repository<AdvertisementPayment>().AddAsync(Paid(officeId, ad));
        await uow.SaveChangesAsync();
        var notifications = new RecordingNotificationService();

        await UnpaidJobAdvertisements.RunAsync(uow, notifications, Now);

        Assert.Equal(JobAdvertisementStatus.Published, (await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == ad.Id))!.Status);
        Assert.Empty(notifications.UserCalls);
    }

    [Theory]
    [InlineData(20, true)]   // due in 20 hours → warned once
    [InlineData(30, false)]  // due in 30 hours → too early
    public async Task UnpaidAd_IsWarnedADayBefore(int hoursLeft, bool expectWarning)
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var (employer, ad) = Build(officeId, Now.AddHours(hoursLeft));
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.SaveChangesAsync();
        var notifications = new RecordingNotificationService();

        await UnpaidJobAdvertisements.RunAsync(uow, notifications, Now);
        await UnpaidJobAdvertisements.RunAsync(uow, notifications, Now.AddMinutes(5));

        Assert.Equal(expectWarning ? 1 : 0, notifications.UserCalls.Count(c => c.EventType == "JobAdvertisement.PaymentDueSoon"));
        Assert.Equal(JobAdvertisementStatus.Published, (await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == ad.Id))!.Status);
    }

    [Fact]
    public async Task PaymentOnAStoppedAd_PublishesItAgain()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var package = new JobAdvertisementPackage
        {
            Id = Guid.NewGuid(), OfficeId = officeId, Name = "أساسية", Level = 1, Price = 120, Currency = "EGP", CvViewLimit = 10, DurationDays = 15,
        };
        var (employer, ad) = Build(officeId, DateTime.UtcNow.AddDays(-1));
        ad.JobAdvertisementPackageId = package.Id;
        ad.ExpiresAt = DateTime.UtcNow.AddDays(10);
        ad.Status = JobAdvertisementStatus.ApprovedAwaitingPayment;
        ad.StoppedForNonPaymentAt = DateTime.UtcNow.AddHours(-2);
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisementPackage>().AddAsync(package);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.SaveChangesAsync();

        var service = new JobAdvertisementReviewService(
            uow, new FakeNotificationService(), new FakeFileStorage(), new ConfigurationBuilder().Build(), new NoRefundsService());
        var result = await service.ConfirmPaymentAsync(officeId, Guid.NewGuid(), ad.Id, new MemoryStream([1]), "r.pdf", "application/pdf", 1);

        Assert.True(result.IsSuccess);
        var stored = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == ad.Id);
        Assert.Equal(JobAdvertisementStatus.Published, stored!.Status);
        Assert.Null(stored.StoppedForNonPaymentAt);
        Assert.Null(stored.PaymentDueAt);
    }

    private static async Task<(UnitOfWork Uow, Employer Employer, JobAdvertisement Ad, JobApplication Application)> ApplicantScenarioAsync(
        AppDbContext context, bool paid)
    {
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var (employer, ad) = Build(officeId, Now.AddDays(2));
        var seeker = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "Ali", MobileNumber = "01000000003" };
        var application = new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = seeker.Id };
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.Repository<JobSeekerProfile>().AddAsync(seeker);
        await uow.Repository<JobApplication>().AddAsync(application);
        if (paid) await uow.Repository<AdvertisementPayment>().AddAsync(Paid(officeId, ad));
        await uow.SaveChangesAsync();
        return (uow, employer, ad, application);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ContactResult_OnlyAfterPayment(bool paid, bool expectSuccess)
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (uow, employer, _, application) = await ApplicantScenarioAsync(context, paid);
        var service = new ApplicantReviewService(uow, new FakeFileStorage(), new FakeNotificationService());

        var result = await service.UpdateOutcomeAsync(employer.UserId, application.Id,
            new UpdateApplicationOutcomeDto { Outcome = EmployerApplicationOutcome.ContactedRefused });

        Assert.Equal(expectSuccess, result.IsSuccess);
        if (!expectSuccess) Assert.Equal(Application.Common.ResultError.Forbidden, result.Error);
    }

    [Fact]
    public async Task Applicants_AreListedBestMatchFirst_WithTheirPercent()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var (employer, ad) = Build(officeId, Now.AddDays(2));
        ad.CategoryId = categoryId;
        ad.RequiredComputerSkills = true;
        var weak = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "Weak", MobileNumber = "1", DesiredCategoryId = Guid.NewGuid() };
        var strong = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = "Strong", MobileNumber = "2", DesiredCategoryId = categoryId, HasComputerSkills = true };
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.Repository<JobSeekerProfile>().AddAsync(weak);
        await uow.Repository<JobSeekerProfile>().AddAsync(strong);
        // The weak match applied last — date order alone would put it first.
        await uow.Repository<JobApplication>().AddAsync(new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = strong.Id, AppliedAt = Now.AddDays(-2) });
        await uow.Repository<JobApplication>().AddAsync(new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = weak.Id, AppliedAt = Now.AddDays(-1) });
        await uow.SaveChangesAsync();

        var service = new ApplicantReviewService(uow, new FakeFileStorage(), new FakeNotificationService());
        var forEmployer = await service.ListForEmployerAsync(employer.UserId, ad.Id, new JobApplicationQueryDto { PageIndex = 0, PageSize = 20 });
        var forOffice = await service.ListForOfficeAsync(officeId, ad.Id, new JobApplicationQueryDto { PageIndex = 0, PageSize = 20 });

        foreach (var page in new[] { forEmployer.Data!, forOffice.Data! })
        {
            Assert.Equal(["Strong", "Weak"], page.Items.Select(i => i.JobSeekerName));
            Assert.Equal(100, page.Items[0].MatchPercent);
            Assert.Equal(0, page.Items[1].MatchPercent);
            Assert.Equal(2, page.Items[0].TotalConditions);
        }
        Assert.False(forEmployer.Data!.Items[0].IsAdPaid);
    }
}

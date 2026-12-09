using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.CvTopUps;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobAdvertisements;

/// <summary>Confirmed 2026-12-09 (product owner): on a paid, live ad the company can see more CVs by
/// upgrading to a higher package (pays the difference, gets its CV limit and extra days) or buying
/// extra CVs at the office's price; the ad changes only when the office confirms the payment.</summary>
public class CvTopUpTests
{
    private sealed record Scenario(UnitOfWork Uow, Guid OfficeId, Employer Employer, JobAdvertisement Ad,
        JobAdvertisementPackage Basic, JobAdvertisementPackage Advanced, JobAdvertisementPackage Premium, RecordingNotificationService Notifications)
    {
        public CvTopUpService Service => new(Uow, new FakeFileStorage(), Notifications, new ConfigurationBuilder().Build());
    }

    private static async Task<Scenario> BuildAsync(AppDbContext context, bool paid = true, decimal? extraCvPrice = 10)
    {
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var office = new EmploymentOffice { Id = officeId, Name = "Office", Code = "O1", ExtraCvPrice = extraCvPrice };
        var basic = new JobAdvertisementPackage { Id = Guid.NewGuid(), OfficeId = officeId, Name = "الأساسية", Level = 1, Price = 120, CvViewLimit = 15, DurationDays = 15 };
        var advanced = new JobAdvertisementPackage { Id = Guid.NewGuid(), OfficeId = officeId, Name = "المتقدمة", Level = 2, Price = 200, CvViewLimit = 30, DurationDays = 20 };
        var premium = new JobAdvertisementPackage { Id = Guid.NewGuid(), OfficeId = officeId, Name = "المميزة", Level = 3, Price = 350, CvViewLimit = null, DurationDays = 30 };
        var employer = new Employer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LegalName = "Acme", DisplayName = "Acme" };
        var expires = DateTime.UtcNow.AddDays(10);
        var ad = new JobAdvertisement
        {
            Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id, Title = "Chef", Status = JobAdvertisementStatus.Published,
            PublishedAt = DateTime.UtcNow.AddDays(-5), ExpiresAt = expires,
            JobAdvertisementPackageId = basic.Id, PackagePrice = 120, PackageDurationDays = 15, CvViewLimit = 15, CvViewsUsed = 15,
        };
        await uow.Repository<EmploymentOffice>().AddAsync(office);
        foreach (var p in new[] { basic, advanced, premium }) await uow.Repository<JobAdvertisementPackage>().AddAsync(p);
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        if (paid)
            await uow.Repository<AdvertisementPayment>().AddAsync(new AdvertisementPayment
            {
                Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = employer.Id, JobAdvertisementId = ad.Id,
                Amount = 120, PaymentStatus = PaymentStatus.Paid, PaidAt = DateTime.UtcNow.AddDays(-4), RecordedBy = Guid.NewGuid(),
            });
        await uow.SaveChangesAsync();
        return new Scenario(uow, officeId, employer, ad, basic, advanced, premium, new RecordingNotificationService());
    }

    private static Task<Tawzeef.Application.Common.ServiceResult<CvTopUpDto>> ConfirmAsync(Scenario s, Guid topUpId) =>
        s.Service.ConfirmAsync(s.OfficeId, Guid.NewGuid(), topUpId, new MemoryStream([1]), "r.png", "image/png", 1);

    [Fact]
    public async Task UnpaidAd_CannotRequest()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context, paid: false);

        var options = (await s.Service.GetForEmployerAsync(s.Employer.UserId, s.Ad.Id)).Data!;
        var request = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "ExtraCvs", ExtraCvCount = 5 });

        Assert.False(options.CanRequest);
        Assert.False(request.IsSuccess);
    }

    [Fact]
    public async Task Options_AreTheHigherPackagesAtThePriceDifference_AndTheExtraCvPrice()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);

        var options = (await s.Service.GetForEmployerAsync(s.Employer.UserId, s.Ad.Id)).Data!;

        Assert.True(options.CanRequest);
        Assert.Equal(10, options.ExtraCvPrice);
        Assert.Collection(options.Upgrades,
            u => { Assert.Equal(s.Advanced.Id, u.PackageId); Assert.Equal(80, u.Amount); Assert.Equal(5, u.ExtraDays); Assert.Equal(30, u.CvViewLimit); },
            u => { Assert.Equal(s.Premium.Id, u.PackageId); Assert.Equal(230, u.Amount); Assert.Equal(15, u.ExtraDays); Assert.Null(u.CvViewLimit); });
    }

    [Fact]
    public async Task ExtraCvs_AddedOnlyWhenTheOfficeConfirms_OneRequestAtATime()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);

        var request = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "ExtraCvs", ExtraCvCount = 5 });
        var second = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "ExtraCvs", ExtraCvCount = 1 });

        Assert.True(request.IsSuccess);
        Assert.Equal(50, request.Data!.Amount);
        Assert.False(second.IsSuccess);
        Assert.Equal(15, (await s.Uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == s.Ad.Id))!.CvViewLimit);
        Assert.Contains(s.Notifications.OfficePermissionCalls, c => c.EventType == "JobAdvertisement.CvTopUpRequested");

        var confirmed = await ConfirmAsync(s, request.Data.Id);

        Assert.True(confirmed.IsSuccess);
        Assert.Equal(20, (await s.Uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == s.Ad.Id))!.CvViewLimit);
        Assert.Contains(s.Notifications.UserCalls, c => c.RecipientUserId == s.Employer.UserId && c.EventType == "JobAdvertisement.CvTopUpPaid");
    }

    [Fact]
    public async Task Upgrade_GivesTheNewLimitAndDays_ThenOnlyHigherPackagesRemain()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        var expiresBefore = s.Ad.ExpiresAt!.Value;

        var request = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "PackageUpgrade", ToPackageId = s.Advanced.Id });
        await ConfirmAsync(s, request.Data!.Id);

        var ad = (await s.Uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == s.Ad.Id))!;
        Assert.Equal(30, ad.CvViewLimit);
        Assert.Equal(expiresBefore.AddDays(5), ad.ExpiresAt);
        Assert.Equal(s.Basic.Id, ad.JobAdvertisementPackageId); // the bought package stays as bought

        var options = (await s.Service.GetForEmployerAsync(s.Employer.UserId, s.Ad.Id)).Data!;
        var only = Assert.Single(options.Upgrades);
        Assert.Equal(s.Premium.Id, only.PackageId);
        Assert.Equal(150, only.Amount);   // 350 - (120 + 80)
        Assert.Equal(10, only.ExtraDays); // 30 - (15 + 5)
    }

    [Fact]
    public async Task Rejected_LeavesTheAdAsItWas_AndTellsTheCompany()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        var request = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "ExtraCvs", ExtraCvCount = 3 });

        var rejected = await s.Service.RejectAsync(s.OfficeId, Guid.NewGuid(), request.Data!.Id, "المبلغ موصلش");

        Assert.Equal("Rejected", rejected.Data!.Status);
        Assert.Equal(15, (await s.Uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == s.Ad.Id))!.CvViewLimit);
        Assert.Contains(s.Notifications.UserCalls, c => c.EventType == "JobAdvertisement.CvTopUpRejected");
    }

    [Fact]
    public async Task PaidTopUp_ShowsInTheAccountsLedger()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var s = await BuildAsync(context);
        var request = await s.Service.RequestAsync(s.Employer.UserId, s.Ad.Id, new RequestCvTopUpDto { Kind = "ExtraCvs", ExtraCvCount = 4 });
        await ConfirmAsync(s, request.Data!.Id);

        var ledger = await new AccountsService(s.Uow, new FakeFileStorage()).SearchAsync(s.OfficeId, new AccountsQueryDto { PageIndex = 0, PageSize = 20 });

        var row = Assert.Single(ledger.Data!.Items, i => i.Kind == AccountsEntryKinds.CvTopUp);
        Assert.Equal(40, row.Amount);
        Assert.Equal(4, row.ExtraCvCount);
    }
}

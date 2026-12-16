using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Refunds;

/// <summary>Confirmed 2026-12-08: full / amount / percentage refunds with a transfer image; the ad
/// closes; the accounts ledger shows the refund as a negative row deducted from the totals.</summary>
public class AdvertisementRefundServiceTests
{
    private sealed record Setup(AppDbContext Context, AdvertisementRefundService Service, Guid OfficeId, Guid StaffId,
        JobAdvertisement JobAd, CommercialAd CommercialAd);

    private static async Task<Setup> ArrangeAsync()
    {
        var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var staff = TestIdentity.AddUser(context, "مسئول الإعلانات", "ads@example.com");

        var jobAd = new JobAdvertisement { Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = Guid.NewGuid(), Title = "محاسب", Status = JobAdvertisementStatus.Published, PublishedAt = DateTime.UtcNow };
        var commercialAd = new CommercialAd { Id = Guid.NewGuid(), OfficeId = officeId, AdvertiserId = Guid.NewGuid(), Title = "بانر", Status = CommercialAdStatus.Published };
        context.JobAdvertisements.Add(jobAd);
        context.CommercialAds.Add(commercialAd);
        context.AdvertisementPayments.Add(new AdvertisementPayment
        {
            Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = jobAd.EmployerId, JobAdvertisementId = jobAd.Id,
            Amount = 200, Currency = "EGP", PaymentStatus = PaymentStatus.Paid, PaidAt = DateTime.UtcNow, RecordedBy = staff.Id,
        });
        context.CommercialAdPayments.Add(new CommercialAdPayment
        {
            Id = Guid.NewGuid(), OfficeId = officeId, AdvertiserId = commercialAd.AdvertiserId, CommercialAdId = commercialAd.Id,
            Amount = 150, Currency = "EGP", PaymentStatus = PaymentStatus.Paid, PaidAt = DateTime.UtcNow, RecordedBy = staff.Id,
        });
        await context.SaveChangesAsync();

        var service = new AdvertisementRefundService(uow, new FakeNotificationService(), new FakeFileStorage(),
            new ConfigurationBuilder().Build(), TestIdentity.UserManager(context));
        return new Setup(context, service, officeId, staff.Id, jobAd, commercialAd);
    }

    private static Task<ServiceResult<RefundDto>> RefundJob(Setup s, RefundMode mode, decimal? value) =>
        s.Service.RefundJobAdAsync(s.OfficeId, s.StaffId, s.JobAd.Id, new RefundInputDto { Mode = mode, Value = value },
            new MemoryStream([1, 2, 3]), "transfer.png", "image/png", 3);

    [Fact]
    public async Task PercentRefund_ComputesAmount_ClosesAd_AndOnlyOnce()
    {
        var s = await ArrangeAsync();

        var result = await RefundJob(s, RefundMode.Percent, 25);

        Assert.True(result.IsSuccess);
        Assert.Equal(50m, result.Data!.Amount);
        Assert.Equal(25m, result.Data.Percent);
        Assert.Equal("مسئول الإعلانات", result.Data.RefundedByName);
        Assert.Equal(JobAdvertisementStatus.Closed, s.Context.JobAdvertisements.Single().Status);
        Assert.NotNull(s.Context.JobAdvertisements.Single().ClosedAt);
        Assert.Equal(PaymentStatus.Paid, s.Context.AdvertisementPayments.Single().PaymentStatus); // payment row untouched

        var again = await RefundJob(s, RefundMode.Full, null);
        Assert.Equal(ResultError.Conflict, again.Error);
        Assert.Single(s.Context.AdvertisementRefunds);
    }

    [Theory]
    [InlineData(RefundMode.Amount, 250)]
    [InlineData(RefundMode.Amount, 0)]
    [InlineData(RefundMode.Percent, 101)]
    public async Task InvalidAmounts_AreRejected(RefundMode mode, int value)
    {
        var s = await ArrangeAsync();

        var result = await RefundJob(s, mode, value);

        Assert.Equal(ResultError.Validation, result.Error);
        Assert.Empty(s.Context.AdvertisementRefunds);
        Assert.Equal(JobAdvertisementStatus.Published, s.Context.JobAdvertisements.Single().Status);
    }

    [Fact]
    public async Task WrongFileType_IsRejected()
    {
        var s = await ArrangeAsync();
        var result = await s.Service.RefundJobAdAsync(s.OfficeId, s.StaffId, s.JobAd.Id, new RefundInputDto { Mode = RefundMode.Full },
            new MemoryStream([1]), "x.exe", "application/octet-stream", 1);
        Assert.Equal(ResultError.Validation, result.Error);
    }

    [Fact]
    public async Task PayerSeesTheRefund_WithoutTheOfficeOnlyTransferImage()
    {
        var s = await ArrangeAsync();
        var paymentId = s.Context.AdvertisementPayments.Single().Id;
        Assert.Null(await PayerRefunds.LoadAsync(new UnitOfWork(s.Context), AdvertisementKind.Job, paymentId, default));

        await RefundJob(s, RefundMode.Percent, 50);

        var seen = await PayerRefunds.LoadAsync(new UnitOfWork(s.Context), AdvertisementKind.Job, paymentId, default);
        Assert.NotNull(seen);
        Assert.Equal((100m, 50m, "EGP"), (seen!.Amount, seen.Percent, seen.Currency));
        Assert.Equal(string.Empty, seen.ReceiptUrl);
        Assert.Null(seen.RefundedByName);
        // The commercial payment of the same office has no refund.
        var commercialPaymentId = s.Context.CommercialAdPayments.Single().Id;
        Assert.Null(await PayerRefunds.LoadAsync(new UnitOfWork(s.Context), AdvertisementKind.Commercial, commercialPaymentId, default));
    }

    [Fact]
    public async Task CommercialRefund_ClosesAd_AndAccountsShowNetTotals()
    {
        var s = await ArrangeAsync();

        var commercial = await s.Service.RefundCommercialAdAsync(s.OfficeId, s.StaffId, s.CommercialAd.Id,
            new RefundInputDto { Mode = RefundMode.Full }, new MemoryStream([1]), "t.jpg", "image/jpeg", 1);
        Assert.True(commercial.IsSuccess);
        Assert.Equal(CommercialAdStatus.Closed, s.Context.CommercialAds.Single().Status);
        await RefundJob(s, RefundMode.Amount, 30);

        var accounts = new AccountsService(new UnitOfWork(s.Context), new FakeFileStorage());
        var summary = (await accounts.GetMonthSummaryAsync(s.OfficeId, null, null, null)).Data!;
        Assert.Equal(350m, summary.TotalIn);       // 200 job + 150 commercial
        Assert.Equal(180m, summary.TotalRefunded); // 150 + 30
        Assert.Equal(170m, summary.TotalAmount);
        Assert.Equal((2, 2), (summary.PaymentsCount, summary.RefundsCount));

        var rows = (await accounts.SearchAsync(s.OfficeId, new AccountsQueryDto())).Data!.Items;
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.Kind == AccountsEntryKinds.CommercialAdPayment && r.Amount == 150);
        Assert.Contains(rows, r => r.Kind == AccountsEntryKinds.Refund && r.Amount == -30 && r.RecordedByName == "مسئول الإعلانات");

        var otherOffice = (await accounts.GetMonthSummaryAsync(Guid.NewGuid(), null, null, null)).Data!;
        Assert.Equal(0m, otherOffice.TotalIn);
    }
}

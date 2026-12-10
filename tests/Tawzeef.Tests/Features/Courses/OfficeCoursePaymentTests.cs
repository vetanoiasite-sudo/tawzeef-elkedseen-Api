using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Courses;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Courses;

/// <summary>El-Kedseen 2026-12-10: محاسب الكورسات records course money; it shows in the accounts.</summary>
public class OfficeCoursePaymentTests
{
    private static async Task<(UnitOfWork Uow, OfficeCoursePaymentService Service, Guid OfficeId, Guid CourseId)> ArrangeAsync(AppDbContext context)
    {
        var uow = new UnitOfWork(context);
        var office = new EmploymentOffice { Id = Guid.NewGuid(), Name = "Kedseen", Code = "K" };
        var course = new OfficeCourse { Id = Guid.NewGuid(), OfficeId = office.Id, Title = "فوتوشوب" };
        await uow.Repository<EmploymentOffice>().AddAsync(office);
        await uow.Repository<OfficeCourse>().AddAsync(course);
        await uow.SaveChangesAsync();
        return (uow, new OfficeCoursePaymentService(uow, new FakeFileStorage(), new ConfigurationBuilder().Build()), office.Id, course.Id);
    }

    private static RecordOfficeCoursePaymentDto Pay(decimal amount, bool refund = false) =>
        new() { PayerName = "مينا", PayerPhone = "01000000000", Amount = amount, IsRefund = refund };

    [Fact]
    public async Task Payments_AndRefunds_AddUp_RefundCantExceedWhatCameIn()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId, courseId) = await ArrangeAsync(context);
        var user = Guid.NewGuid();

        await service.RecordAsync(officeId, courseId, user, Pay(600), null, null, null, 0);
        await service.RecordAsync(officeId, courseId, user, Pay(400), null, null, null, 0);
        Assert.False((await service.RecordAsync(officeId, courseId, user, Pay(1500, refund: true), null, null, null, 0)).IsSuccess);

        var result = (await service.RecordAsync(officeId, courseId, user, Pay(200, refund: true), null, null, null, 0)).Data!;
        Assert.Equal((1000m, 200m, 800m, 2), (result.TotalPaid, result.TotalRefunded, result.Net, result.PaymentsCount));
    }

    [Fact]
    public async Task FutureDates_AndWrongReceiptTypes_AreRefused()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId, courseId) = await ArrangeAsync(context);
        var future = Pay(100);
        future.PaidOn = DateOnly.FromDateTime(EgyptTime.Now).AddDays(2);
        Assert.False((await service.RecordAsync(officeId, courseId, Guid.NewGuid(), future, null, null, null, 0)).IsSuccess);
        Assert.False((await service.RecordAsync(officeId, courseId, Guid.NewGuid(), Pay(100), new MemoryStream([1]), "a.exe", "application/x-msdownload", 1)).IsSuccess);
    }

    [Fact]
    public async Task CourseMoney_ShowsInTheAccounts_RefundAsADeductedRefund()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (uow, service, officeId, courseId) = await ArrangeAsync(context);
        await service.RecordAsync(officeId, courseId, Guid.NewGuid(), Pay(600), null, null, null, 0);
        await service.RecordAsync(officeId, courseId, Guid.NewGuid(), Pay(100, refund: true), null, null, null, 0);

        var accounts = new AccountsService(uow, new FakeFileStorage());
        var now = EgyptTime.Now;
        var summary = (await accounts.GetMonthSummaryAsync(officeId, now.Year, now.Month, null)).Data!;
        Assert.Equal((600m, 100m, 500m), (summary.TotalIn, summary.TotalRefunded, summary.TotalAmount));

        var rows = (await accounts.SearchAsync(officeId, new AccountsQueryDto { Year = now.Year, Month = now.Month })).Data!.Items;
        Assert.Contains(rows, r => r.Kind == AccountsEntryKinds.CoursePayment && r.AdKind == "Course" && r.Amount == 600 && r.AdTitle == "فوتوشوب");
        Assert.Contains(rows, r => r.Kind == AccountsEntryKinds.Refund && r.AdKind == "Course" && r.Amount == -100);
    }

    [Fact]
    public async Task DeletingAPayment_ThatTheRefundsNeed_IsRefused()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (_, service, officeId, courseId) = await ArrangeAsync(context);
        var paid = (await service.RecordAsync(officeId, courseId, Guid.NewGuid(), Pay(300), null, null, null, 0)).Data!;
        var refunded = (await service.RecordAsync(officeId, courseId, Guid.NewGuid(), Pay(300, refund: true), null, null, null, 0)).Data!;

        Assert.False((await service.DeleteAsync(officeId, courseId, paid.Items.Single(i => !i.IsRefund).Id)).IsSuccess);
        Assert.True((await service.DeleteAsync(officeId, courseId, refunded.Items.Single(i => i.IsRefund).Id)).IsSuccess);
        Assert.True((await service.DeleteAsync(officeId, courseId, paid.Items.Single(i => !i.IsRefund).Id)).IsSuccess);
    }
}

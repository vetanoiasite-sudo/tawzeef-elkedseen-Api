using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Offices;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Offices;

/// <summary>El-Kedseen, 2026-12-10: the office reviews only during its working hours (Egypt time,
/// every day, default 8 AM–11 PM), set by the service manager only.</summary>
public class OfficeWorkingHoursTests
{
    private static EmploymentOffice Office() => new() { Id = Guid.NewGuid(), Name = "Kedseen", Code = "K" };

    // December: Egypt is UTC+2.
    [Theory]
    [InlineData(5, 59, false)]   // 7:59 AM
    [InlineData(6, 0, true)]     // 8:00 AM
    [InlineData(20, 59, true)]   // 10:59 PM
    [InlineData(21, 0, false)]   // 11:00 PM
    [InlineData(23, 30, false)]  // 1:30 AM next day
    public void DefaultHours_AreEightToEleven_EgyptTime(int utcHour, int utcMinute, bool open)
    {
        var utc = new DateTime(2026, 12, 10, utcHour, utcMinute, 0, DateTimeKind.Utc);
        Assert.Equal(open, OfficeWorkingHours.IsOpen(Office(), utc));
    }

    [Fact]
    public void NextOpen_IsTodayBeforeStart_TomorrowAfterEnd_NullWhileOpen()
    {
        var office = Office();
        Assert.Equal(new DateTime(2026, 12, 10, 6, 0, 0, DateTimeKind.Utc),
            OfficeWorkingHours.NextOpenUtc(office, new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc),
            OfficeWorkingHours.NextOpenUtc(office, new DateTime(2026, 12, 10, 21, 30, 0, DateTimeKind.Utc)));
        Assert.Null(OfficeWorkingHours.NextOpenUtc(office, new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc)));
    }

    [Theory]
    [InlineData(8, 23, true)]
    [InlineData(0, 24, true)]
    [InlineData(10, 10, false)]
    [InlineData(23, 8, false)]
    [InlineData(-1, 5, false)]
    [InlineData(8, 25, false)]
    public void Validation(int start, int end, bool valid) => Assert.Equal(valid, OfficeWorkingHours.IsValid(start, end));

    [Fact]
    public async Task OnlyTheServiceManager_ChangesTheHours_AndTheyAreSaved()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var office = Office();
        var manager = Guid.NewGuid();
        var staff = Guid.NewGuid();
        await uow.Repository<EmploymentOffice>().AddAsync(office);
        await uow.Repository<UserOfficeMembership>().AddRangeAsync([
            new UserOfficeMembership { Id = Guid.NewGuid(), UserId = manager, OfficeId = office.Id, Role = OfficeRole.OfficeAdmin, MembershipStatus = MembershipStatus.Active },
            new UserOfficeMembership { Id = Guid.NewGuid(), UserId = staff, OfficeId = office.Id, Role = OfficeRole.OfficeStaff, MembershipStatus = MembershipStatus.Active },
        ]);
        await uow.SaveChangesAsync();
        var service = new OfficeService(uow, new FakeFileStorage(), new ConfigurationBuilder().Build());

        var byStaff = await service.SetWorkingHoursAsync(office.Id, staff, new UpdateOfficeWorkingHoursDto { StartHour = 9, EndHour = 17 });
        Assert.False(byStaff.IsSuccess);

        var invalid = await service.SetWorkingHoursAsync(office.Id, manager, new UpdateOfficeWorkingHoursDto { StartHour = 17, EndHour = 9 });
        Assert.False(invalid.IsSuccess);

        var ok = await service.SetWorkingHoursAsync(office.Id, manager, new UpdateOfficeWorkingHoursDto { StartHour = 9, EndHour = 17 });
        Assert.True(ok.IsSuccess);
        var saved = await uow.Repository<EmploymentOffice>().GetByIdAsync(office.Id);
        Assert.Equal((9, 17), (saved!.WorkingHoursStart, saved.WorkingHoursEnd));

        var read = await service.GetWorkingHoursAsync();
        Assert.Equal((9, 17), (read.Data!.StartHour, read.Data.EndHour));
    }
}

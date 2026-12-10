using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Offices;

/// <summary>El-Kedseen (2026-12-10): one office only — nobody picks an office, the backend always
/// uses TheOffice.</summary>
public class SingleOfficeTests
{
    [Fact]
    public async Task TheOffice_IsTheActiveOne_NotATurnedOffLeftover()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var active = new EmploymentOffice { Id = Guid.NewGuid(), Name = "Kedseen", Code = "K", CreationDate = DateTime.UtcNow };
        await uow.Repository<EmploymentOffice>().AddRangeAsync([
            new EmploymentOffice { Id = Guid.NewGuid(), Name = "Old", Code = "O", Status = OfficeStatus.Inactive, CreationDate = DateTime.UtcNow.AddYears(-1) },
            active,
        ]);
        await uow.SaveChangesAsync();

        Assert.Equal(active.Id, (await TheOffice.GetAsync(uow, default))!.Id);
    }

    [Fact]
    public async Task TheOffice_IsNull_WhenThereIsNoActiveOffice()
    {
        await using var context = InMemoryDbContextFactory.Create();
        Assert.Null(await TheOffice.GetAsync(new UnitOfWork(context), default));
    }

    [Fact]
    public async Task EmployerPackages_AreTheOfficesThree_CreatedOnFirstUse()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var office = new EmploymentOffice { Id = Guid.NewGuid(), Name = "Kedseen", Code = "K" };
        await uow.Repository<EmploymentOffice>().AddAsync(office);
        await uow.SaveChangesAsync();

        var result = await new JobAdvertisementService(uow, new FakeNotificationService()).ListActivePackagesAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal([1, 2, 3], result.Data!.Select(p => p.Level));
        Assert.All(await uow.Repository<JobAdvertisementPackage>().ListAsync(), p => Assert.Equal(office.Id, p.OfficeId));
    }
}

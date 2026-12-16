using Tawzeef.Application.Features.CommercialAdPackages;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Domain.Entities.CommercialAds;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobAdvertisementPackages;

/// <summary>BUSINESS_REQUIREMENTS.md §21's tenant isolation rule applied to the per-office package
/// catalogue, plus the 2026-12-06 decision: exactly 3 fixed, always-on packages per office; the
/// office edits price/duration (+ CV limit for job ads) only.</summary>
public class JobAdvertisementPackageServiceTests
{
    [Fact]
    public async Task ListForOfficeAsync_OfficeWithNoPackages_GetsTheThreeDefaults()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();

        var result = await new JobAdvertisementPackageService(uow).ListForOfficeAsync(officeId);

        Assert.True(result.IsSuccess);
        Assert.Equal([1, 2, 3], result.Data!.Select(p => p.Level));
        Assert.Equal([120m, 200m, 350m], result.Data!.Select(p => p.Price));
        Assert.Equal([15, 30, (int?)null], result.Data!.Select(p => p.CvViewLimit));
        Assert.Equal(3, (await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == officeId)).Count); // saved
    }

    [Fact]
    public async Task ListForOfficeAsync_KeepsOwnPrices_AddsMissingLevel_TurnsOffExtrasAndDuplicates()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var otherOfficeId = Guid.NewGuid();
        var oldest = DateTime.UtcNow.AddDays(-10);

        await uow.Repository<JobAdvertisementPackage>().AddRangeAsync(
        [
            new() { Id = Guid.NewGuid(), OfficeId = officeId, Name = "أساسية", Level = 1, Price = 99, Currency = "EGP", DurationDays = 10, CreationDate = oldest },
            new() { Id = Guid.NewGuid(), OfficeId = officeId, Name = "مكررة", Level = 1, Price = 1, Currency = "EGP", DurationDays = 1 },
            new() { Id = Guid.NewGuid(), OfficeId = officeId, Name = "مميزة مقفولة", Level = 3, Price = 400, Currency = "EGP", DurationDays = 30, IsActive = false },
            new() { Id = Guid.NewGuid(), OfficeId = officeId, Name = "رابعة", Level = 4, Price = 900, Currency = "EGP", DurationDays = 60 },
            new() { Id = Guid.NewGuid(), OfficeId = otherOfficeId, Name = "Other office's", Level = 2, Price = 999, Currency = "EGP", DurationDays = 1 },
        ]);
        await uow.SaveChangesAsync();

        var result = await new JobAdvertisementPackageService(uow).ListForOfficeAsync(officeId);

        Assert.Equal([1, 2, 3], result.Data!.Select(p => p.Level));
        var data = result.Data!;
        Assert.Equal(99m, data[0].Price);   // its own (oldest) level-1 package kept, not the default
        Assert.Equal(200m, data[1].Price);  // missing level 2 added with the default
        Assert.Equal(400m, data[2].Price);  // turned-off level 3 switched back on
        Assert.All(data, p => Assert.True(p.IsActive));
        var all = await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == officeId);
        Assert.False(all.Single(p => p.Name == "مكررة").IsActive);
        Assert.False(all.Single(p => p.Level == 4).IsActive);
        Assert.Equal(999m, (await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == otherOfficeId)).Single().Price);
    }

    [Fact]
    public async Task UpdateAsync_ChangesOnlyPriceDurationAndCvLimit()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var service = new JobAdvertisementPackageService(uow);
        var basic = (await service.ListForOfficeAsync(officeId)).Data![0];

        var result = await service.UpdateAsync(officeId, Guid.NewGuid(), basic.Id, new UpdateJobAdvertisementPackageDto
        {
            Price = 175, CvViewLimit = 25, DurationDays = 18, // still under the advanced package (2026-12-16 order rule)
        });

        Assert.True(result.IsSuccess);
        Assert.Equal((175m, 25, 18), (result.Data!.Price, result.Data.CvViewLimit, result.Data.DurationDays));
        Assert.Equal(("الباقة الأساسية", 1, "EGP"), (result.Data.Name, result.Data.Level, result.Data.Currency));
    }

    [Fact]
    public async Task UpdateAsync_PackageBelongsToAnotherOffice_ReturnsNotFound()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var otherOfficeId = Guid.NewGuid();
        var service = new JobAdvertisementPackageService(uow);
        var others = (await service.ListForOfficeAsync(otherOfficeId)).Data!;

        var result = await service.UpdateAsync(Guid.NewGuid(), Guid.NewGuid(), others[0].Id, new UpdateJobAdvertisementPackageDto
        {
            Price = 150, CvViewLimit = 20, DurationDays = 15,
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(Application.Common.ResultError.NotFound, result.Error);
    }

    [Fact]
    public async Task CommercialPackages_OfficeWithNoPackages_GetsTheThreeDefaults_AndEditsPriceAndDaysOnly()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var service = new CommercialAdPackageService(uow);

        var list = (await service.ListForOfficeAsync(officeId)).Data!;
        Assert.Equal([1, 2, 3], list.Select(p => p.Level));
        Assert.Equal([150m, 300m, 500m], list.Select(p => p.Price));

        var updated = await service.UpdateAsync(officeId, Guid.NewGuid(), list[2].Id, new UpdateCommercialAdPackageDto { Price = 650, DurationDays = 45 });
        Assert.Equal((650m, 45, 3), (updated.Data!.Price, updated.Data.DurationDays, updated.Data.Level));
        Assert.Equal(3, (await uow.Repository<CommercialAdPackage>().ListAsync(p => p.OfficeId == officeId && p.IsActive)).Count);
    }
}

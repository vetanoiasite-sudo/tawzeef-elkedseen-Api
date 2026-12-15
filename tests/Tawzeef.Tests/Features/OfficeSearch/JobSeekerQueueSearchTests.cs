using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.OfficeSearch;

/// <summary>Confirmed 2026-12-15 (UX review, product owner): the office's job-seeker list has one
/// search box — name, mobile (any spelling), national ID or email.</summary>
public class JobSeekerQueueSearchTests
{
    private static async Task<(JobSeekerReviewService Service, Guid OfficeId)> SeedAsync(UnitOfWork uow)
    {
        var officeId = Guid.NewGuid();
        (string Name, string Mobile, string NationalId, string Email)[] people =
        [
            ("مينا جرجس", "01011112222", "29001011234567", "mina@example.com"),
            ("مريم فهمي", "01233334444", "29505051234567", "mariam@example.com"),
        ];
        foreach (var p in people)
        {
            var profile = new JobSeekerProfile
            {
                Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FullName = p.Name,
                MobileNumber = p.Mobile, NationalId = p.NationalId, Email = p.Email,
            };
            await uow.Repository<JobSeekerProfile>().AddAsync(profile);
            await uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
            {
                Id = Guid.NewGuid(), JobSeekerId = profile.Id, OfficeId = officeId, ReviewStatus = JobSeekerReviewStatus.Submitted,
            });
        }
        await uow.SaveChangesAsync();
        return (new JobSeekerReviewService(uow, new FakeFileStorage(), new FakeNotificationService()), officeId);
    }

    [Theory]
    [InlineData("مينا")]
    [InlineData("+201011112222")]      // typed in international form, stored as 010…
    [InlineData("1111")]               // part of the number
    [InlineData("29001011234567")]
    [InlineData("mina@")]
    public async Task Search_FindsTheOnePerson(string search)
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (service, officeId) = await SeedAsync(new UnitOfWork(context));

        var result = await service.ListQueueAsync(officeId, new JobSeekerReviewQueryDto { Search = search });

        Assert.True(result.IsSuccess);
        var only = Assert.Single(result.Data!.Items);
        Assert.Equal("مينا جرجس", only.FullName);
    }

    [Fact]
    public async Task NoSearch_ListsEveryone()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var (service, officeId) = await SeedAsync(new UnitOfWork(context));

        var result = await service.ListQueueAsync(officeId, new JobSeekerReviewQueryDto { Search = "  " });

        Assert.Equal(2, result.Data!.TotalCount);
    }
}

using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Entities.Platform;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.JobAdvertisements;

/// <summary>Confirmed 2026-12-02: the employer picks the category + structured requirements from
/// fixed lists (JobAdvertisementRequirements validates them for both the employer and the office),
/// and approval notifies matching job seekers once per ad at JobMatchCalculator's threshold.</summary>
public class StructuredRequirementsTests
{
    private sealed record Arranged(
        UnitOfWork Uow, Employer Employer, Guid OfficeId, JobAdvertisementPackage Package,
        JobCategory Engineering, JobCategory Accounting, JobTitleOption EngineerTitle);

    private static async Task<Arranged> ArrangeAsync(AppDbContext context)
    {
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var employer = new Employer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LegalName = "Acme", DisplayName = "Acme" };
        var package = new JobAdvertisementPackage
        {
            Id = Guid.NewGuid(), OfficeId = officeId, Name = "Ø£Ø³Ø§Ø³ÙŠØ©", Level = 1,
            Price = 100, Currency = "EGP", CvViewLimit = 10, DurationDays = 30,
        };
        var engineering = new JobCategory { Id = Guid.NewGuid(), Name = JobCategorySeed.EngineeringCategoryName };
        var accounting = new JobCategory { Id = Guid.NewGuid(), Name = "Ù…Ø­Ø§Ø³Ø¨Ø© ÙˆÙ…Ø§Ù„ÙŠØ©" };
        var engineerTitle = new JobTitleOption { Id = Guid.NewGuid(), CategoryId = engineering.Id, Name = "Ù…Ù‡Ù†Ø¯Ø³ Ù…Ø¯Ù†ÙŠ" };

        // El-Kedseen (2026-12-10): the ad always goes through the one office (TheOffice).
        await uow.Repository<EmploymentOffice>().AddAsync(new EmploymentOffice { Id = officeId, Name = "Office", Code = "OFF" });
        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<EmployerOfficeApplication>().AddAsync(new EmployerOfficeApplication
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, OfficeId = officeId, VerificationStatus = EmployerVerificationStatus.Approved,
        });
        await uow.Repository<JobAdvertisementPackage>().AddAsync(package);
        await uow.Repository<JobCategory>().AddRangeAsync([engineering, accounting]);
        await uow.Repository<JobTitleOption>().AddAsync(engineerTitle);
        await uow.SaveChangesAsync();

        return new Arranged(uow, employer, officeId, package, engineering, accounting, engineerTitle);
    }

    private static CreateJobAdvertisementDto Dto(Arranged a, Guid? categoryId) => new()
    {
        JobAdvertisementPackageId = a.Package.Id,
        Title = "Ù…Ù‡Ù†Ø¯Ø³ Ù…ÙˆÙ‚Ø¹",
        CategoryId = categoryId,
    };

    [Fact]
    public async Task CreateAsync_PersistsEveryRequirementAndLanguageRow()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var dto = Dto(a, a.Engineering.Id);
        dto.RequiredJobTitle = " Ù…Ù‡Ù†Ø¯Ø³ Ù…Ø¯Ù†ÙŠ ";
        dto.RequiredCareerLevel = CareerLevel.Experienced;
        dto.RequiredDetailedCareerLevel = DetailedCareerLevel.Senior;
        dto.RequiredComputerSkills = true;
        dto.RequiredEducationLevel = RequiredEducationLevel.Higher;
        dto.Terms = new JobAdTermsInputDto { RequiredExperience = ExperienceRange.ThreeToFiveYears };
        dto.RequiredConscription = ConscriptionRequirement.CompletedOnly;
        dto.RequiredLanguages =
        [
            new() { LanguageCode = LanguageCode.English, MinLevel = LanguageProficiencyLevel.VeryGood },
            new() { LanguageCode = LanguageCode.German, MinLevel = LanguageProficiencyLevel.Fair },
        ];

        var service = new JobAdvertisementService(a.Uow, new FakeNotificationService());
        var result = await service.CreateAsync(a.Employer.UserId, dto);

        Assert.True(result.IsSuccess);
        var saved = await a.Uow.Repository<JobAdvertisement>().FindAsync(x => x.Id == result.Data!.Id);
        Assert.Equal(a.Engineering.Id, saved!.CategoryId);
        Assert.Equal("Ù…Ù‡Ù†Ø¯Ø³ Ù…Ø¯Ù†ÙŠ", saved.RequiredJobTitle);
        Assert.Equal(CareerLevel.Experienced, saved.RequiredCareerLevel);
        Assert.Equal(DetailedCareerLevel.Senior, saved.RequiredDetailedCareerLevel);
        Assert.True(saved.RequiredComputerSkills);
        Assert.Equal(RequiredEducationLevel.Higher, saved.RequiredEducationLevel);
        Assert.Equal(ExperienceRange.ThreeToFiveYears, saved.RequiredExperience);
        Assert.Equal(ConscriptionRequirement.CompletedOnly, saved.RequiredConscription);

        var languages = await a.Uow.Repository<JobAdvertisementLanguageRequirement>().ListAsync(l => l.JobAdvertisementId == saved.Id);
        Assert.Equal(2, languages.Count);
        Assert.Equal(JobCategorySeed.EngineeringCategoryName, result.Data!.CategoryName);
        Assert.Equal(2, result.Data.RequiredLanguages.Count);
        Assert.Equal("Higher", result.Data.RequiredEducationLevel);
    }

    [Fact]
    public async Task UpdateAsync_ReplacesLanguageRows_AndNormalizesUnspecifiedAndZero()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var service = new JobAdvertisementService(a.Uow, new FakeNotificationService());
        var createDto = Dto(a, a.Accounting.Id);
        createDto.RequiredLanguages = [new() { LanguageCode = LanguageCode.English, MinLevel = LanguageProficiencyLevel.Good }];
        var created = await service.CreateAsync(a.Employer.UserId, createDto);

        var updateDto = new UpdateJobAdvertisementDto
        {
            JobAdvertisementPackageId = a.Package.Id, Title = "Ù…Ø­Ø§Ø³Ø¨", CategoryId = a.Accounting.Id,
            RequiredCareerLevel = CareerLevel.Unspecified,
            Terms = new JobAdTermsInputDto { RequiredExperience = ExperienceRange.NoExperience },
            RequiredLanguages = [new() { LanguageCode = LanguageCode.French, MinLevel = LanguageProficiencyLevel.Fair }],
        };
        var result = await service.UpdateAsync(a.Employer.UserId, created.Data!.Id, updateDto);

        Assert.True(result.IsSuccess);
        var saved = await a.Uow.Repository<JobAdvertisement>().FindAsync(x => x.Id == created.Data.Id);
        Assert.Null(saved!.RequiredCareerLevel);
        Assert.Null(saved.RequiredExperience);
        var languages = await a.Uow.Repository<JobAdvertisementLanguageRequirement>().ListAsync(l => l.JobAdvertisementId == saved.Id);
        Assert.Single(languages);
        Assert.Equal(LanguageCode.French, languages[0].LanguageCode);
    }

    [Fact]
    public async Task CreateAsync_DetailedCareerLevelOnNonEngineeringCategory_IsDropped()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var dto = Dto(a, a.Accounting.Id);
        dto.RequiredDetailedCareerLevel = DetailedCareerLevel.Senior;

        var result = await new JobAdvertisementService(a.Uow, new FakeNotificationService()).CreateAsync(a.Employer.UserId, dto);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Data!.RequiredDetailedCareerLevel);
    }

    [Fact]
    public async Task CreateAsync_InvalidInputs_AreRejected()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var service = new JobAdvertisementService(a.Uow, new FakeNotificationService());

        var noCategory = await service.CreateAsync(a.Employer.UserId, Dto(a, null));
        Assert.Equal(Application.Common.ResultError.Validation, noCategory.Error);

        var unknownCategory = await service.CreateAsync(a.Employer.UserId, Dto(a, Guid.NewGuid()));
        Assert.Equal(Application.Common.ResultError.Validation, unknownCategory.Error);

        var titleFromOtherCategory = Dto(a, a.Accounting.Id);
        titleFromOtherCategory.RequiredJobTitle = a.EngineerTitle.Name;
        Assert.Equal(Application.Common.ResultError.Validation, (await service.CreateAsync(a.Employer.UserId, titleFromOtherCategory)).Error);

        var otherLanguage = Dto(a, a.Accounting.Id);
        otherLanguage.RequiredLanguages = [new() { LanguageCode = LanguageCode.Other, MinLevel = LanguageProficiencyLevel.Good }];
        Assert.Equal(Application.Common.ResultError.Validation, (await service.CreateAsync(a.Employer.UserId, otherLanguage)).Error);

        var duplicateLanguage = Dto(a, a.Accounting.Id);
        duplicateLanguage.RequiredLanguages =
        [
            new() { LanguageCode = LanguageCode.English, MinLevel = LanguageProficiencyLevel.Good },
            new() { LanguageCode = LanguageCode.English, MinLevel = LanguageProficiencyLevel.Fair },
        ];
        Assert.Equal(Application.Common.ResultError.Validation, (await service.CreateAsync(a.Employer.UserId, duplicateLanguage)).Error);

        Assert.Equal(0, await a.Uow.Repository<JobAdvertisement>().CountAsync());
    }

    [Fact]
    public async Task AssignCategoryAsync_SetsCategoryAndTitle_AndDropsDetailedLevelOutsideEngineering()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var ad = new JobAdvertisement
        {
            Id = Guid.NewGuid(), OfficeId = a.OfficeId, EmployerId = a.Employer.Id, Title = "Job",
            Status = JobAdvertisementStatus.UnderReview, CategoryId = a.Engineering.Id,
            RequiredDetailedCareerLevel = DetailedCareerLevel.Senior,
        };
        await a.Uow.Repository<JobAdvertisement>().AddAsync(ad);
        await a.Uow.SaveChangesAsync();
        var service = new JobAdvertisementReviewService(a.Uow, new RecordingNotificationService(), new FakeFileStorage(), new ConfigurationBuilder().Build(), new NoRefundsService());

        var wrongTitle = await service.AssignCategoryAsync(a.OfficeId, ad.Id, new AssignJobCategoryDto { CategoryId = a.Accounting.Id, RequiredJobTitle = a.EngineerTitle.Name });
        Assert.Equal(Application.Common.ResultError.Validation, wrongTitle.Error);

        var result = await service.AssignCategoryAsync(a.OfficeId, ad.Id, new AssignJobCategoryDto { CategoryId = a.Accounting.Id });

        Assert.True(result.IsSuccess);
        var saved = await a.Uow.Repository<JobAdvertisement>().FindAsync(x => x.Id == ad.Id);
        Assert.Equal(a.Accounting.Id, saved!.CategoryId);
        Assert.Null(saved.RequiredJobTitle);
        Assert.Null(saved.RequiredDetailedCareerLevel);
        Assert.Equal(a.Accounting.Name, result.Data!.CategoryName);
    }

    [Fact]
    public async Task ApproveAsync_NotifiesOnlySeekersAtOrAboveThreshold_AndOnlyOncePerAd()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var a = await ArrangeAsync(context);
        var ad = new JobAdvertisement
        {
            Id = Guid.NewGuid(), OfficeId = a.OfficeId, EmployerId = a.Employer.Id, Title = "Ù…Ø­Ø§Ø³Ø¨",
            Status = JobAdvertisementStatus.UnderReview, CategoryId = a.Accounting.Id,
            JobAdvertisementPackageId = a.Package.Id, RequiredComputerSkills = true,
        };
        var fullMatch = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), DesiredCategoryId = a.Accounting.Id, HasComputerSkills = true }; // 100%
        var halfMatch = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), DesiredCategoryId = a.Accounting.Id }; // 50%
        var otherCategory = new JobSeekerProfile { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), DesiredCategoryId = a.Engineering.Id, HasComputerSkills = true };
        await a.Uow.Repository<JobAdvertisement>().AddAsync(ad);
        await a.Uow.Repository<JobSeekerProfile>().AddRangeAsync([fullMatch, halfMatch, otherCategory]);
        foreach (var seeker in new[] { fullMatch, halfMatch, otherCategory })
        {
            await a.Uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
            {
                Id = Guid.NewGuid(), JobSeekerId = seeker.Id, OfficeId = a.OfficeId, ReviewStatus = JobSeekerReviewStatus.Approved,
            });
        }
        await a.Uow.SaveChangesAsync();

        var notifications = new RecordingNotificationService();
        var service = new JobAdvertisementReviewService(a.Uow, notifications, new FakeFileStorage(), new ConfigurationBuilder().Build(), new NoRefundsService());

        var first = await service.ApproveAsync(a.OfficeId, Guid.NewGuid(), ad.Id);

        Assert.True(first.IsSuccess);
        var matchCalls = notifications.UserCalls.Where(c => c.EventType == "JobAdvertisement.NewInCategory").ToList();
        Assert.Single(matchCalls);
        Assert.Equal(fullMatch.UserId, matchCalls[0].RecipientUserId);
        Assert.Contains("100%", matchCalls[0].Message);
        var saved = await a.Uow.Repository<JobAdvertisement>().FindAsync(x => x.Id == ad.Id);
        Assert.NotNull(saved!.MatchNotificationsSentAt);

        // Employer edits a live ad -> back to UnderReview -> re-approved: no second round.
        saved.Status = JobAdvertisementStatus.UnderReview;
        await a.Uow.SaveChangesAsync();
        var second = await service.ApproveAsync(a.OfficeId, Guid.NewGuid(), ad.Id);

        Assert.True(second.IsSuccess);
        Assert.Single(notifications.UserCalls, c => c.EventType == "JobAdvertisement.NewInCategory");
    }
}

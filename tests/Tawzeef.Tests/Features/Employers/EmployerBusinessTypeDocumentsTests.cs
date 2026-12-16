using Tawzeef.Application.Features.Employers;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Employers;

/// <summary>Confirmed 2026-12-03 (product owner): a pharmacy also needs its pharmacy licence, a
/// shop also needs its lease contract + shop licence; anything else needs only the base 3.</summary>
public class EmployerBusinessTypeDocumentsTests
{
    [Fact]
    public void RequiredDocuments_DependOnBusinessType()
    {
        Assert.Equal(3, EmployerRequiredDocuments.For(EmployerBusinessType.Other).Count);
        Assert.Equal(
            [EmployerDocumentType.CommercialRegister, EmployerDocumentType.TaxCard, EmployerDocumentType.OwnerNationalId, EmployerDocumentType.PharmacyLicense],
            EmployerRequiredDocuments.For(EmployerBusinessType.Pharmacy));
        Assert.Equal(
            [EmployerDocumentType.CommercialRegister, EmployerDocumentType.TaxCard, EmployerDocumentType.OwnerNationalId, EmployerDocumentType.ShopLeaseContract, EmployerDocumentType.ShopLicense],
            EmployerRequiredDocuments.For(EmployerBusinessType.Shop));
    }

    [Theory]
    [InlineData(EmployerBusinessType.Other, false)]
    [InlineData(EmployerBusinessType.Pharmacy, true)]
    public async Task ApprovingTheBase3_ApprovesOnlyWhenNothingElseIsRequired(EmployerBusinessType type, bool stillUnderReview)
    {
        var (uow, service, officeId, employer, application, docs) = await SeedAsync(type,
            EmployerDocumentType.CommercialRegister, EmployerDocumentType.TaxCard, EmployerDocumentType.OwnerNationalId);

        foreach (var doc in docs) Assert.True((await service.ApproveDocumentAsync(officeId, Guid.NewGuid(), employer.Id, doc.Id)).IsSuccess);

        var reloaded = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.Id == application.Id);
        Assert.Equal(stillUnderReview ? EmployerVerificationStatus.UnderReview : EmployerVerificationStatus.Approved, reloaded!.VerificationStatus);
    }

    [Fact]
    public async Task Pharmacy_IsApproved_OnceThePharmacyLicenceIsApprovedToo()
    {
        var (uow, service, officeId, employer, application, docs) = await SeedAsync(EmployerBusinessType.Pharmacy,
            EmployerDocumentType.CommercialRegister, EmployerDocumentType.TaxCard, EmployerDocumentType.OwnerNationalId, EmployerDocumentType.PharmacyLicense);

        foreach (var doc in docs) await service.ApproveDocumentAsync(officeId, Guid.NewGuid(), employer.Id, doc.Id);

        var reloaded = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.Id == application.Id);
        Assert.Equal(EmployerVerificationStatus.Approved, reloaded!.VerificationStatus);
    }

    [Fact]
    public async Task MissingCompanyData_AllDocumentsApproved_StaysUnderReviewUntilFilledIn()
    {
        var (uow, service, officeId, employer, application, docs) = await SeedAsync(EmployerBusinessType.Other,
            EmployerDocumentType.CommercialRegister, EmployerDocumentType.TaxCard, EmployerDocumentType.OwnerNationalId);
        employer.Address = null;
        employer.BusinessActivity = " ";
        uow.Repository<Employer>().Update(employer);
        await uow.SaveChangesAsync();

        foreach (var doc in docs) Assert.True((await service.ApproveDocumentAsync(officeId, Guid.NewGuid(), employer.Id, doc.Id)).IsSuccess);
        var reloaded = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.Id == application.Id);
        Assert.Equal(EmployerVerificationStatus.UnderReview, reloaded!.VerificationStatus);

        var manual = await service.ApproveProfileAsync(officeId, Guid.NewGuid(), employer.Id);
        Assert.False(manual.IsSuccess);
        Assert.Contains("العنوان", string.Join(" ", manual.ErrorMessages));
        Assert.Contains("نشاط الشركة", string.Join(" ", manual.ErrorMessages));

        // The office fills it in, then approves.
        Assert.True((await service.UpdateAsync(officeId, employer.Id, new UpdateEmployerProfileDto
        {
            Governorate = "القاهرة", City = "مدينة نصر", Address = "شارع 2", BusinessActivity = "تجارة",
        })).IsSuccess);
        Assert.True((await service.ApproveProfileAsync(officeId, Guid.NewGuid(), employer.Id)).IsSuccess);
    }

    [Fact]
    public async Task OfficeChangingTypeToShop_SendsAnApprovedEmployerBackToReview()
    {
        var (uow, service, officeId, employer, application, _) = await SeedAsync(EmployerBusinessType.Other);
        application.VerificationStatus = EmployerVerificationStatus.Approved;
        uow.Repository<EmployerOfficeApplication>().Update(application);
        await uow.SaveChangesAsync();

        var result = await service.UpdateAsync(officeId, employer.Id, new UpdateEmployerProfileDto { BusinessType = EmployerBusinessType.Shop });

        Assert.True(result.IsSuccess);
        Assert.Equal("Shop", result.Data!.BusinessType);
        Assert.Contains("ShopLicense", result.Data.RequiredDocumentTypes);
        var reloaded = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.Id == application.Id);
        Assert.Equal(EmployerVerificationStatus.UnderReview, reloaded!.VerificationStatus);
    }

    [Fact]
    public async Task OfficeTypoFix_WithoutTypeChange_KeepsApproval()
    {
        var (uow, service, officeId, employer, application, _) = await SeedAsync(EmployerBusinessType.Other);
        application.VerificationStatus = EmployerVerificationStatus.Approved;
        uow.Repository<EmployerOfficeApplication>().Update(application);
        await uow.SaveChangesAsync();

        var result = await service.UpdateAsync(officeId, employer.Id, new UpdateEmployerProfileDto { Address = "شارع 1", Website = "example.com" });

        Assert.True(result.IsSuccess);
        Assert.Equal("https://example.com", result.Data!.Website);
        var reloaded = await uow.Repository<EmployerOfficeApplication>().FindAsync(a => a.Id == application.Id);
        Assert.Equal(EmployerVerificationStatus.Approved, reloaded!.VerificationStatus);
    }

    [Fact]
    public async Task OfficeUpdate_RejectsABadWebsite()
    {
        var (_, service, officeId, employer, _, _) = await SeedAsync(EmployerBusinessType.Other);
        var result = await service.UpdateAsync(officeId, employer.Id, new UpdateEmployerProfileDto { Website = "not a link" });
        Assert.False(result.IsSuccess);
    }

    private static async Task<(UnitOfWork Uow, EmployerReviewService Service, Guid OfficeId, Employer Employer, EmployerOfficeApplication Application, List<EmployerDocument> Docs)>
        SeedAsync(EmployerBusinessType type, params EmployerDocumentType[] documentTypes)
    {
        var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var employer = new Employer
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LegalName = "Co", DisplayName = "Co", BusinessType = type,
            Governorate = "القاهرة", City = "مدينة نصر", Address = "شارع 1", BusinessActivity = "تجارة",
        };
        var application = new EmployerOfficeApplication
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, OfficeId = officeId, VerificationStatus = EmployerVerificationStatus.UnderReview,
        };
        var docs = documentTypes.Select(t => new EmployerDocument
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, DocumentType = t, SecureFileReference = "k", OriginalFileName = "f.pdf",
            MimeType = "application/pdf", FileSizeBytes = 1, ReviewStatus = DocumentReviewStatus.Pending, IsActive = true,
        }).ToList();

        await uow.Repository<Employer>().AddAsync(employer);
        await uow.Repository<EmployerOfficeApplication>().AddAsync(application);
        foreach (var d in docs) await uow.Repository<EmployerDocument>().AddAsync(d);
        await uow.SaveChangesAsync();

        return (uow, new EmployerReviewService(uow, new FakeFileStorage(), new FakeNotificationService()), officeId, employer, application, docs);
    }
}

using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Domain.Entities.JobAdvertisements;

namespace Tawzeef.Application.Features.JobAdvertisements;

internal static class JobAdvertisementMapping
{
    /// <summary>Plain ad fields only — the category and every Required* field go through
    /// JobAdvertisementRequirements.ApplyAsync, which validates them first.</summary>
    public static JobAdvertisement ApplyFrom(this JobAdvertisement ad, CreateJobAdvertisementDto dto)
    {
        ad.JobAdvertisementPackageId = dto.JobAdvertisementPackageId;
        ad.Title = dto.Title.Trim();
        ad.Description = dto.Description?.Trim();
        ad.Address = dto.Address?.Trim();
        ad.Governorate = dto.Governorate?.Trim();
        ad.City = dto.City?.Trim();
        ad.SalaryMin = dto.SalaryMin;
        ad.VacancyCount = dto.VacancyCount <= 0 ? 1 : dto.VacancyCount;
        return ad;
    }

    public static JobAdvertisementListItemDto ToListItemDto(
        this JobAdvertisement ad, string? employerDisplayName = null, string? categoryName = null,
        string? officeName = null, JobAdvertisementPackage? package = null) => new()
    {
        Id = ad.Id,
        Title = ad.Title,
        City = ad.City,
        CategoryId = ad.CategoryId,
        CategoryName = categoryName,
        Status = ad.Status.ToString(),
        VacancyCount = ad.VacancyCount,
        RequiredJobTitle = ad.RequiredJobTitle,
        RequiredCareerLevel = ad.RequiredCareerLevel?.ToString(),
        RequiredDetailedCareerLevel = ad.RequiredDetailedCareerLevel?.ToString(),
        RequiredComputerSkills = ad.RequiredComputerSkills,
        RequiredEducationLevel = ad.RequiredEducationLevel?.ToString(),
        RequiredExperience = ad.RequiredExperience?.ToString(),
        RequiredConscription = ad.RequiredConscription?.ToString(),
        SubmittedAt = ad.SubmittedAt,
        PublishedAt = ad.PublishedAt,
        ExpiresAt = ad.ExpiresAt,
        PaymentDueAt = ad.PaymentDueAt,
        StoppedForNonPaymentAt = ad.StoppedForNonPaymentAt,
        EmployerDisplayName = employerDisplayName,
        OfficeId = ad.OfficeId,
        OfficeName = officeName,
        // The package as this ad bought it (agreed price), not its current price (2026-12-03).
        Package = package?.AsAgreedFor(ad).ToDto(),
    };

    public static JobAdvertisementDto ToDto(
        this JobAdvertisement ad, AdvertisementPayment? payment = null, string? employerDisplayName = null,
        string? categoryName = null, string? officeName = null,
        JobAdvertisementPackage? package = null, string? officePaymentContactPhone = null,
        IEnumerable<JobAdvertisementLanguageRequirement>? languages = null) => new()
    {
        Id = ad.Id,
        Title = ad.Title,
        Description = ad.Description,
        Address = ad.Address,
        CategoryId = ad.CategoryId,
        CategoryName = categoryName,
        Governorate = ad.Governorate,
        City = ad.City,
        SalaryMin = ad.SalaryMin,
        VacancyCount = ad.VacancyCount,
        Terms = JobAdvertisementTerms.ToDto(ad),
        RequiredJobTitle = ad.RequiredJobTitle,
        RequiredCareerLevel = ad.RequiredCareerLevel?.ToString(),
        RequiredDetailedCareerLevel = ad.RequiredDetailedCareerLevel?.ToString(),
        RequiredComputerSkills = ad.RequiredComputerSkills,
        RequiredEducationLevel = ad.RequiredEducationLevel?.ToString(),
        RequiredConscription = ad.RequiredConscription?.ToString(),
        RequiredLanguages = JobAdvertisementRequirements.ToDtos(languages),
        Status = ad.Status.ToString(),
        SubmittedAt = ad.SubmittedAt,
        ApprovedAt = ad.ApprovedAt,
        RejectionReason = ad.RejectionReason,
        PublishedAt = ad.PublishedAt,
        ExpiresAt = ad.ExpiresAt,
        PaymentDueAt = ad.PaymentDueAt,
        StoppedForNonPaymentAt = ad.StoppedForNonPaymentAt,
        ClosedAt = ad.ClosedAt,
        RenewedFromAdvertisementId = ad.RenewedFromAdvertisementId,
        EmployerDisplayName = employerDisplayName,
        OfficeId = ad.OfficeId,
        OfficeName = officeName,
        Payment = payment is null ? null : WithOldPriceFlag(payment.ToDto(), package),
        // The package as this ad bought it (agreed price), not its current price (2026-12-03).
        Package = package?.AsAgreedFor(ad).ToDto(),
        CvViewLimit = ad.CvViewLimit,
        CvViewsUsed = ad.CvViewsUsed,
        OfficePaymentContactPhone = officePaymentContactPhone,
    };

    private static AdvertisementPaymentDto WithOldPriceFlag(AdvertisementPaymentDto dto, JobAdvertisementPackage? currentPackage)
    {
        dto.IsOldPrice = AgreedPackageTerms.IsOldPrice(dto.Amount, dto.Currency, currentPackage);
        dto.CurrentPackagePrice = dto.IsOldPrice ? currentPackage!.Price : null;
        return dto;
    }

    public static AdvertisementPaymentDto ToDto(this AdvertisementPayment p) => new()
    {
        Id = p.Id,
        PaymentStatus = p.PaymentStatus.ToString(),
        Amount = p.Amount,
        Currency = p.Currency,
        PaymentMethod = p.PaymentMethod,
        PaidAt = p.PaidAt,
        ReceiptUrl = $"/api/office/accounts/payments/{p.Id}/receipt",
    };
}

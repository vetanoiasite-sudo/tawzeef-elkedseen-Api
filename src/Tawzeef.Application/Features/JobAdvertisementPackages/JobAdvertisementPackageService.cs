using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;

namespace Tawzeef.Application.Features.JobAdvertisementPackages;

/// <summary>Confirmed 2026-12-06 (product owner): exactly 3 fixed, always-on packages per office
/// (OfficeDefaultPackages). No create / activate / deactivate — the office edits price, duration
/// and CV-view limit only. Ads keep the terms they were bought at (AgreedPackageTerms).</summary>
public class JobAdvertisementPackageService(IUnitOfWork uow) : IJobAdvertisementPackageService
{
    public async Task<ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>> ListForOfficeAsync(Guid officeId, CancellationToken ct = default)
    {
        // Self-heal: an office created before packages were seeded (or with a level missing) gets
        // its 3 here, so the page is never empty with no way to add one.
        if (await OfficeDefaultPackages.EnsureJobAdvertisementAsync(uow, officeId, ct))
            await uow.SaveChangesAsync(ct);

        var packages = await uow.Repository<JobAdvertisementPackage>().ListAsync(p => p.OfficeId == officeId && p.IsActive, ct: ct);
        return ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>.Success(
            packages.OrderBy(p => p.Level).Select(p => p.ToDto()).ToList());
    }

    public async Task<ServiceResult<JobAdvertisementPackageDto>> UpdateAsync(
        Guid officeId, Guid userId, Guid id, UpdateJobAdvertisementPackageDto dto, CancellationToken ct = default)
    {
        var package = await uow.Repository<JobAdvertisementPackage>().FindAsync(
            p => p.Id == id && p.OfficeId == officeId && p.IsActive, ct: ct);
        if (package is null) return ServiceResult<JobAdvertisementPackageDto>.NotFound("الباقة دي مش موجودة.");

        var others = await uow.Repository<JobAdvertisementPackage>().ListAsync(
            p => p.OfficeId == officeId && p.IsActive && p.Id != package.Id, ct: ct);
        static PackageOrder.Terms? TermsOf(JobAdvertisementPackage? p) =>
            p is null ? null : new(p.Name, p.Price, p.Currency, p.DurationDays, p.CvViewLimit);
        var orderError = PackageOrder.Check(
            new(package.Name, dto.Price, package.Currency, dto.DurationDays, dto.CvViewLimit),
            TermsOf(others.Where(p => p.Level < package.Level).MaxBy(p => p.Level)),
            TermsOf(others.Where(p => p.Level > package.Level).MinBy(p => p.Level)),
            withCvs: true);
        if (orderError is not null) return ServiceResult<JobAdvertisementPackageDto>.Invalid(orderError);

        package.ApplyUpdate(dto);
        package.ModifiedBy = userId;
        package.ModifiedDate = DateTime.UtcNow;
        uow.Repository<JobAdvertisementPackage>().Update(package);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobAdvertisementPackageDto>.Success(package.ToDto());
    }
}

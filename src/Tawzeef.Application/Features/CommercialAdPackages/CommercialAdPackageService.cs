using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.CommercialAds;

namespace Tawzeef.Application.Features.CommercialAdPackages;

/// <summary>Confirmed 2026-12-06 (product owner): exactly 3 fixed, always-on packages per office
/// whose levels fix the placements (OfficeDefaultPackages). No create / activate / deactivate —
/// the office edits price and duration only.</summary>
public class CommercialAdPackageService(IUnitOfWork uow) : ICommercialAdPackageService
{
    public async Task<ServiceResult<IReadOnlyList<CommercialAdPackageDto>>> ListForOfficeAsync(Guid officeId, CancellationToken ct = default)
    {
        // Self-heal — see JobAdvertisementPackageService.ListForOfficeAsync.
        if (await OfficeDefaultPackages.EnsureCommercialAsync(uow, officeId, ct))
            await uow.SaveChangesAsync(ct);

        var packages = await uow.Repository<CommercialAdPackage>().ListAsync(p => p.OfficeId == officeId && p.IsActive, ct: ct);
        return ServiceResult<IReadOnlyList<CommercialAdPackageDto>>.Success(
            packages.OrderBy(p => p.Level).Select(p => p.ToDto()).ToList());
    }

    public async Task<ServiceResult<CommercialAdPackageDto>> UpdateAsync(
        Guid officeId, Guid userId, Guid id, UpdateCommercialAdPackageDto dto, CancellationToken ct = default)
    {
        var package = await uow.Repository<CommercialAdPackage>().FindAsync(
            p => p.Id == id && p.OfficeId == officeId && p.IsActive, ct: ct);
        if (package is null) return ServiceResult<CommercialAdPackageDto>.NotFound("الباقة دي مش موجودة.");

        var others = await uow.Repository<CommercialAdPackage>().ListAsync(
            p => p.OfficeId == officeId && p.IsActive && p.Id != package.Id, ct: ct);
        static PackageOrder.Terms? TermsOf(CommercialAdPackage? p) =>
            p is null ? null : new(p.Name, p.Price, p.Currency, p.DurationDays);
        var orderError = PackageOrder.Check(
            new(package.Name, dto.Price, package.Currency, dto.DurationDays),
            TermsOf(others.Where(p => p.Level < package.Level).MaxBy(p => p.Level)),
            TermsOf(others.Where(p => p.Level > package.Level).MinBy(p => p.Level)),
            withCvs: false);
        if (orderError is not null) return ServiceResult<CommercialAdPackageDto>.Invalid(orderError);

        package.ApplyUpdate(dto);
        package.ModifiedBy = userId;
        package.ModifiedDate = DateTime.UtcNow;
        uow.Repository<CommercialAdPackage>().Update(package);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<CommercialAdPackageDto>.Success(package.ToDto());
    }
}

using Tawzeef.Application.Common;
using Tawzeef.Application.Features.CommercialAdPackages;
using Tawzeef.Domain.Common;

namespace Tawzeef.Application.Features.CommercialAds;

public interface ICommercialAdService
{
    Task<ServiceResult<PagedResult<CommercialAdListItemDto>>> ListMineAsync(Guid userId, CommercialAdQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<CommercialAdDto>> GetMineByIdAsync(Guid userId, Guid id, CancellationToken ct = default);

    /// <summary>What the create/edit-ad form offers in its package picker — active packages only,
    /// of the one office (El-Kedseen, 2026-12-10) — no auth beyond being a logged-in Advertiser;
    /// this is pricing info, not sensitive.</summary>
    Task<ServiceResult<IReadOnlyList<CommercialAdPackageDto>>> ListActivePackagesAsync(CancellationToken ct = default);

    Task<ServiceResult<CommercialAdDto>> CreateAsync(
        Guid userId, CreateCommercialAdDto dto, Stream imageContent, string imageFileName, string imageContentType, long imageFileSizeBytes, CancellationToken ct = default);

    Task<ServiceResult<CommercialAdDto>> UpdateAsync(Guid userId, Guid id, UpdateCommercialAdDto dto, CancellationToken ct = default);
    Task<ServiceResult<CommercialAdDto>> SubmitForReviewAsync(Guid userId, Guid id, CancellationToken ct = default);

    /// <summary>Public, no auth — every Published, not-yet-expired ad whose PlacementLevel covers
    /// this placement (CommercialAdPlacementRules.LevelCoversPlacement), newest first.</summary>
    Task<ServiceResult<List<PublicCommercialAdDto>>> ListPublicAsync(CommercialAdPlacement placement, CancellationToken ct = default);

    /// <summary>Public, no auth. Null if the ad has no image on file, or doesn't exist.</summary>
    Task<CommercialAdImageFileDto?> GetImageFileAsync(Guid id, CancellationToken ct = default);
    Task<CommercialAdImageFileDto?> GetMyImageFileAsync(Guid userId, Guid id, CancellationToken ct = default);
}

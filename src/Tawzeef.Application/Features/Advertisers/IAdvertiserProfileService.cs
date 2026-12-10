using Tawzeef.Application.Common;

namespace Tawzeef.Application.Features.Advertisers;

public interface IAdvertiserProfileService
{
    Task<ServiceResult<AdvertiserProfileDto>> GetMyProfileAsync(Guid userId, CancellationToken ct = default);

    Task<ServiceResult<AdvertiserProfileDto>> UpdateMyProfileAsync(Guid userId, UpdateAdvertiserProfileDto dto, CancellationToken ct = default);

    /// <summary>Every office (active or not), each paired with this advertiser's own status there —
    /// "NotSubmitted" when no application row exists yet for that office.</summary>
    Task<ServiceResult<List<AdvertiserOfficeStatusDto>>> GetMyOfficeApplicationsAsync(Guid userId, CancellationToken ct = default);


    Task<ServiceResult<AdvertiserProfileDto>> UploadLogoAsync(
        Guid userId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default);

    /// <summary>Public, no auth. Null if the advertiser has no logo, or doesn't exist.</summary>
    Task<AdvertiserLogoFileDto?> GetLogoFileAsync(Guid advertiserId, CancellationToken ct = default);
}

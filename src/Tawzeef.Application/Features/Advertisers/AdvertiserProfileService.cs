using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Advertisers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Advertisers;

public class AdvertiserProfileService(IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration) : IAdvertiserProfileService
{
    private static readonly string[] LogoAllowedMimeTypes = ["image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<AdvertiserProfileDto>> GetMyProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<AdvertiserProfileDto>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        return ServiceResult<AdvertiserProfileDto>.Success(advertiser.ToDto());
    }

    public async Task<ServiceResult<AdvertiserProfileDto>> UpdateMyProfileAsync(Guid userId, UpdateAdvertiserProfileDto dto, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<AdvertiserProfileDto>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        advertiser.DisplayName = dto.DisplayName.Trim();
        advertiser.RepresentativeName = dto.RepresentativeName?.Trim();
        advertiser.CompanyPhone = dto.CompanyPhone?.Trim();
        advertiser.CompanyEmail = dto.CompanyEmail?.Trim();
        uow.Repository<Advertiser>().Update(advertiser);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<AdvertiserProfileDto>.Success(advertiser.ToDto());
    }

    public async Task<ServiceResult<List<AdvertiserOfficeStatusDto>>> GetMyOfficeApplicationsAsync(Guid userId, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<List<AdvertiserOfficeStatusDto>>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        return ServiceResult<List<AdvertiserOfficeStatusDto>>.Success(await BuildOfficeStatusListAsync(advertiser.Id, ct));
    }

    public async Task<ServiceResult<AdvertiserProfileDto>> UploadLogoAsync(
        Guid userId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.UserId == userId, ct: ct);
        if (advertiser is null) return ServiceResult<AdvertiserProfileDto>.NotFound("مفيش حساب معلن مربوط بالمستخدم ده.");

        if (!LogoAllowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<AdvertiserProfileDto>.Invalid("نوع الملف غير مدعوم — يُسمح فقط بـ JPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<AdvertiserProfileDto>.Invalid($"حجم الملف كبير جدًا — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousStorageKey = advertiser.LogoStorageKey;

        advertiser.LogoStorageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        advertiser.LogoOriginalFileName = originalFileName;
        advertiser.LogoContentType = contentType;
        uow.Repository<Advertiser>().Update(advertiser);
        await uow.SaveChangesAsync(ct);

        if (previousStorageKey is not null)
            await fileStorage.DeleteAsync(previousStorageKey, ct);

        return ServiceResult<AdvertiserProfileDto>.Success(advertiser.ToDto());
    }

    public async Task<AdvertiserLogoFileDto?> GetLogoFileAsync(Guid advertiserId, CancellationToken ct = default)
    {
        var advertiser = await uow.Repository<Advertiser>().FindAsync(a => a.Id == advertiserId, ct: ct);
        if (advertiser?.LogoStorageKey is null) return null;

        var content = await fileStorage.OpenReadAsync(advertiser.LogoStorageKey, ct);
        return new AdvertiserLogoFileDto
        {
            Content = content,
            FileName = advertiser.LogoOriginalFileName ?? "logo",
            ContentType = advertiser.LogoContentType ?? "application/octet-stream",
        };
    }

    private async Task<List<AdvertiserOfficeStatusDto>> BuildOfficeStatusListAsync(Guid advertiserId, CancellationToken ct)
    {
        var applications = await uow.Repository<AdvertiserOfficeApplication>().ListAsync(a => a.AdvertiserId == advertiserId, ct: ct);
        var appliedOfficeIds = applications.Select(a => a.OfficeId).ToHashSet();

        var offices = await uow.Repository<EmploymentOffice>().ListAsync(
            o => o.Status == OfficeStatus.Active || appliedOfficeIds.Contains(o.Id), ct: ct);
        var applicationsByOffice = applications.ToDictionary(a => a.OfficeId);

        return offices
            .Select(o => applicationsByOffice.TryGetValue(o.Id, out var a)
                ? a.ToDto(o)
                : new AdvertiserOfficeStatusDto { OfficeId = o.Id, OfficeName = o.ArName ?? o.Name, City = o.City, VerificationStatus = "NotSubmitted" })
            .OrderBy(x => x.OfficeName)
            .ToList();
    }
}

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.OfficeUsers;

public class OfficeUserProfileService(
    IUnitOfWork uow, UserManager<ApplicationUser> userManager, IFileStorage fileStorage, IConfiguration configuration)
    : IOfficeUserProfileService
{
    // Same shared "what can an office upload" policy as every other personal photo in this app
    // (JobSeekerProfileService.UploadPhotoAsync).
    private static readonly string[] AllowedPhotoMimeTypes = ["image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<OfficeUserProfileDto>> GetMyProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return ServiceResult<OfficeUserProfileDto>.NotFound("المستخدم ده مش موجود.");

        return ServiceResult<OfficeUserProfileDto>.Success(await ToDtoAsync(user, ct));
    }

    public async Task<ServiceResult<OfficeUserProfileDto>> UpdateMyProfileAsync(
        Guid userId, UpdateOfficeUserProfileDto dto, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return ServiceResult<OfficeUserProfileDto>.NotFound("المستخدم ده مش موجود.");

        user.FullName = dto.FullName.Trim();
        await userManager.UpdateAsync(user);

        return ServiceResult<OfficeUserProfileDto>.Success(await ToDtoAsync(user, ct));
    }

    public async Task<ServiceResult<OfficeUserProfileDto>> UploadPhotoAsync(
        Guid userId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return ServiceResult<OfficeUserProfileDto>.NotFound("المستخدم ده مش موجود.");

        if (!AllowedPhotoMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<OfficeUserProfileDto>.Invalid("نوع الملف ده مش مدعوم — الصورة الشخصية لازم تكون JPG أو PNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<OfficeUserProfileDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousStorageKey = user.PhotoStorageKey;

        user.PhotoStorageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        user.PhotoOriginalFileName = originalFileName;
        user.PhotoContentType = contentType;
        await userManager.UpdateAsync(user);

        if (previousStorageKey is not null)
            await fileStorage.DeleteAsync(previousStorageKey, ct);

        return ServiceResult<OfficeUserProfileDto>.Success(await ToDtoAsync(user, ct));
    }

    public async Task<ServiceResult<OfficeUserPhotoFileDto>> GetPhotoAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return ServiceResult<OfficeUserPhotoFileDto>.NotFound("المستخدم ده مش موجود.");
        if (user.PhotoStorageKey is null) return ServiceResult<OfficeUserPhotoFileDto>.NotFound("مفيش صورة محفوظة.");

        var stream = await fileStorage.OpenReadAsync(user.PhotoStorageKey, ct);
        return ServiceResult<OfficeUserPhotoFileDto>.Success(new OfficeUserPhotoFileDto
        {
            Content = stream,
            FileName = user.PhotoOriginalFileName ?? "photo",
            ContentType = user.PhotoContentType ?? "application/octet-stream",
        });
    }

    private async Task<OfficeUserProfileDto> ToDtoAsync(ApplicationUser user, CancellationToken ct)
    {
        var membership = await uow.Repository<UserOfficeMembership>().FindAsync(
            m => m.UserId == user.Id && m.MembershipStatus == MembershipStatus.Active, ct: ct);

        string? officeName = null;
        if (membership is not null)
        {
            var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == membership.OfficeId, ct: ct);
            officeName = office?.ArName ?? office?.Name;
        }

        return new OfficeUserProfileDto
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            Role = user.IsSuperAdmin ? "SuperAdmin" : membership?.Role.ToString() ?? string.Empty,
            OfficeName = officeName,
            HasPhoto = user.PhotoStorageKey != null,
            PhotoVersion = FileVersion.Of(user.PhotoStorageKey),
        };
    }
}

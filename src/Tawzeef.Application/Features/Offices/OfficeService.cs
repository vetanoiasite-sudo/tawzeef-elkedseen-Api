using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Offices;

/// <summary>El-Kedseen (2026-12-10): one office only — creating, turning off and listing offices
/// publicly by id are gone (DbInitializer creates the office on an empty database). What stays:
/// the office's own data and logo, edited by its admin or by the SuperAdmin.</summary>
public class OfficeService(IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration) : IOfficeService
{
    // Same confirmed decision as every other upload in this app (RBAC_PERMISSIONS.md §0 item 24),
    // restricted further to images only for a logo.
    private static readonly string[] LogoAllowedMimeTypes = ["image/jpeg", "image/png"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;

    public async Task<ServiceResult<IReadOnlyList<OfficeDto>>> ListAsync(CancellationToken ct = default)
    {
        var offices = await uow.Repository<EmploymentOffice>().ListAsync(ct: ct);
        return ServiceResult<IReadOnlyList<OfficeDto>>.Success(offices.Select(o => o.ToDto()).ToList());
    }

    public async Task<ServiceResult<IReadOnlyList<PublicOfficeDto>>> ListPublicAsync(CancellationToken ct = default)
    {
        var offices = await uow.Repository<EmploymentOffice>().ListAsync(o => o.Status == OfficeStatus.Active, ct: ct);
        return ServiceResult<IReadOnlyList<PublicOfficeDto>>.Success(offices.Select(o => o.ToPublicDto()).ToList());
    }

    public async Task<ServiceResult<OfficeDto>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().GetByIdAsync(id, ct);
        if (office is null) return ServiceResult<OfficeDto>.NotFound("المكتب ده مش موجود.");

        return ServiceResult<OfficeDto>.Success(office.ToDto());
    }

    public async Task<ServiceResult<OfficeDto>> UpdateAsync(Guid id, UpdateOfficeDto dto, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().GetByIdAsync(id, ct);
        if (office is null) return ServiceResult<OfficeDto>.NotFound("المكتب ده مش موجود.");

        string? paymentContactPhone = null;
        if (!string.IsNullOrWhiteSpace(dto.PaymentContactPhone))
        {
            paymentContactPhone = EgyptianMobile.NormalizeMobileOrLandline(dto.PaymentContactPhone);
            if (paymentContactPhone is null) return ServiceResult<OfficeDto>.Invalid(EgyptianMobile.InvalidContactMessage);
        }

        office.Name = dto.Name.Trim();
        office.ArName = dto.ArName?.Trim();
        office.Address = dto.Address?.Trim();
        office.Governorate = dto.Governorate?.Trim();
        office.City = dto.City?.Trim();
        office.Phone = dto.Phone?.Trim();
        office.Email = dto.Email?.Trim();
        office.PaymentContactPhone = paymentContactPhone;

        uow.Repository<EmploymentOffice>().Update(office);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<OfficeDto>.Success(office.ToDto());
    }

    public async Task<ServiceResult<OfficeDto>> UploadLogoAsync(
        Guid officeId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().GetByIdAsync(officeId, ct);
        if (office is null) return ServiceResult<OfficeDto>.NotFound("المكتب ده مش موجود.");

        if (!LogoAllowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<OfficeDto>.Invalid("نوع الملف ده مش مدعوم — مسموح بس بـ JPG وPNG.");

        var maxSizeBytes = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (fileSizeBytes <= 0 || fileSizeBytes > maxSizeBytes)
            return ServiceResult<OfficeDto>.Invalid($"حجم الملف كبير أوي — الحد الأقصى {maxSizeBytes / (1024 * 1024)} ميجابايت.");

        var previousStorageKey = office.LogoStorageKey;

        office.LogoStorageKey = await fileStorage.SaveAsync(content, originalFileName, contentType, ct);
        office.LogoOriginalFileName = originalFileName;
        office.LogoContentType = contentType;
        uow.Repository<EmploymentOffice>().Update(office);
        await uow.SaveChangesAsync(ct);

        // Only delete the old file once the new one is safely saved and committed — never leave a
        // gap where a crash mid-upload loses the only logo on file.
        if (previousStorageKey is not null)
            await fileStorage.DeleteAsync(previousStorageKey, ct);

        return ServiceResult<OfficeDto>.Success(office.ToDto());
    }

    public async Task<ServiceResult<OfficeWorkingHoursDto>> GetWorkingHoursAsync(CancellationToken ct = default)
    {
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<OfficeWorkingHoursDto>.NotFound(TheOffice.UnavailableMessage);
        return ServiceResult<OfficeWorkingHoursDto>.Success(ToWorkingHoursDto(office));
    }

    public async Task<ServiceResult<OfficeWorkingHoursDto>> SetWorkingHoursAsync(
        Guid officeId, Guid userId, UpdateOfficeWorkingHoursDto dto, CancellationToken ct = default)
    {
        // Product owner 2026-12-10: the service manager decides the hours — not other staff, even
        // with offices.edit.
        var isServiceManager = await uow.Repository<UserOfficeMembership>().AnyAsync(
            m => m.OfficeId == officeId && m.UserId == userId && m.Role == OfficeRole.OfficeAdmin
                 && m.MembershipStatus == MembershipStatus.Active && m.IsActive, ct);
        if (!isServiceManager)
            return ServiceResult<OfficeWorkingHoursDto>.Forbidden("مدير الخدمة بس هو اللي يقدر يغيّر مواعيد العمل.");

        if (!OfficeWorkingHours.IsValid(dto.StartHour, dto.EndHour))
            return ServiceResult<OfficeWorkingHoursDto>.Invalid("مواعيد العمل مش صحيحة — لازم ساعة البداية تكون قبل ساعة النهاية.");

        var office = await uow.Repository<EmploymentOffice>().GetByIdAsync(officeId, ct);
        if (office is null) return ServiceResult<OfficeWorkingHoursDto>.NotFound("المكتب ده مش موجود.");

        office.WorkingHoursStart = dto.StartHour;
        office.WorkingHoursEnd = dto.EndHour;
        uow.Repository<EmploymentOffice>().Update(office);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeWorkingHoursDto>.Success(ToWorkingHoursDto(office));
    }

    private static OfficeWorkingHoursDto ToWorkingHoursDto(EmploymentOffice office)
    {
        var now = DateTime.UtcNow;
        return new OfficeWorkingHoursDto
        {
            StartHour = office.WorkingHoursStart,
            EndHour = office.WorkingHoursEnd,
            IsOpenNow = OfficeWorkingHours.IsOpen(office, now),
            NextOpenAt = OfficeWorkingHours.NextOpenUtc(office, now),
        };
    }

    public async Task<OfficeLogoFileDto?> GetLogoFileAsync(Guid officeId, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId, ct: ct);
        if (office?.LogoStorageKey is null) return null;

        var content = await fileStorage.OpenReadAsync(office.LogoStorageKey, ct);
        return new OfficeLogoFileDto
        {
            Content = content,
            FileName = office.LogoOriginalFileName ?? "logo",
            ContentType = office.LogoContentType ?? "application/octet-stream",
        };
    }
}

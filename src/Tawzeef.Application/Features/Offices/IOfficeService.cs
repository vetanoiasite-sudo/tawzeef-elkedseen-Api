using Tawzeef.Application.Common;

namespace Tawzeef.Application.Features.Offices;

public interface IOfficeService
{
    Task<ServiceResult<IReadOnlyList<OfficeDto>>> ListAsync(CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<PublicOfficeDto>>> ListPublicAsync(CancellationToken ct = default);

    /// <summary>The office's own "my office profile" GET — same shape as the SuperAdmin's, scoped
    /// by the caller (controller passes currentUser.OfficeId, never a client-supplied id).</summary>
    Task<ServiceResult<OfficeDto>> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<ServiceResult<OfficeDto>> UpdateAsync(Guid id, UpdateOfficeDto dto, CancellationToken ct = default);

    Task<ServiceResult<OfficeDto>> UploadLogoAsync(
        Guid officeId, Stream content, string originalFileName, string contentType, long fileSizeBytes, CancellationToken ct = default);

    Task<OfficeLogoFileDto?> GetLogoFileAsync(Guid officeId, CancellationToken ct = default);

    /// <summary>The one office's working hours + whether it's open now (OfficeWorkingHours).</summary>
    Task<ServiceResult<OfficeWorkingHoursDto>> GetWorkingHoursAsync(CancellationToken ct = default);

    /// <summary>Service manager (OfficeAdmin) of this office only.</summary>
    Task<ServiceResult<OfficeWorkingHoursDto>> SetWorkingHoursAsync(Guid officeId, Guid userId, UpdateOfficeWorkingHoursDto dto, CancellationToken ct = default);
}

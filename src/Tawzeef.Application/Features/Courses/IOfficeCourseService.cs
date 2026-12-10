using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;

namespace Tawzeef.Application.Features.Courses;

/// <summary>El-Kedseen 2026-12-10: the office's public courses — OfficeCourseService's doc comment.</summary>
public interface IOfficeCourseService
{
    // Public — anyone, visitors included.
    Task<ServiceResult<PagedResult<OfficeCourseDto>>> ListPublicAsync(OfficeCourseQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> GetPublicAsync(Guid id, CancellationToken ct = default);
    Task<OfficeCourseImageFileDto?> GetImageAsync(Guid courseId, Guid imageId, CancellationToken ct = default);

    // Office — officecourses.view / officecourses.manage.
    Task<ServiceResult<PagedResult<OfficeCourseDto>>> ListForOfficeAsync(Guid officeId, OfficeCourseQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> GetForOfficeAsync(Guid officeId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> CreateAsync(Guid officeId, SaveOfficeCourseDto dto, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> UpdateAsync(Guid officeId, Guid id, SaveOfficeCourseDto dto, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> PublishAsync(Guid officeId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> UnpublishAsync(Guid officeId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> CancelAsync(Guid officeId, Guid id, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(Guid officeId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> AddImageAsync(Guid officeId, Guid id, Stream content, string fileName, string contentType, long size, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> DeleteImageAsync(Guid officeId, Guid id, Guid imageId, CancellationToken ct = default);
    Task<ServiceResult<OfficeCourseDto>> SetCoverAsync(Guid officeId, Guid id, Guid imageId, CancellationToken ct = default);
}

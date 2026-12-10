using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Domain.Common;

namespace Tawzeef.Application.Features.JobAdvertisements;

/// <summary>Employer self-service — API_DOCUMENTATION.md §3.6's /api/employer/job-advertisements routes.</summary>
public interface IJobAdvertisementService
{
    Task<ServiceResult<PagedResult<JobAdvertisementListItemDto>>> ListMineAsync(Guid userId, JobAdvertisementQueryDto query, CancellationToken ct = default);

    /// <summary>Confirmed 2026-11-30: the employer picks the package themselves while creating the
    /// ad — not the office at payment-confirm time. Active packages only, of the one office
    /// (El-Kedseen, 2026-12-10).</summary>
    Task<ServiceResult<IReadOnlyList<JobAdvertisementPackageDto>>> ListActivePackagesAsync(CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> GetMineByIdAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> CreateAsync(Guid userId, CreateJobAdvertisementDto dto, CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> UpdateAsync(Guid userId, Guid id, UpdateJobAdvertisementDto dto, CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> SubmitForReviewAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> CloseAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<ServiceResult<JobAdvertisementDto>> RenewAsync(Guid userId, Guid id, CancellationToken ct = default);
}

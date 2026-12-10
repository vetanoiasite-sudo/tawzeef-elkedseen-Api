using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobSeekers;

namespace Tawzeef.Application.Features.Exports;

/// <summary>2026-12-10 (product owner): the office downloads its lists and a period report as Excel.
/// Each list file holds exactly what the screen shows for the same filters (all pages, not just the
/// visible one) plus the details the office needs; anyone who can see the screen can download it,
/// personal data included. Every download is written to the audit log.</summary>
public interface IOfficeExportService
{
    Task<ServiceResult<ExcelFileDto>> JobSeekersAsync(Guid officeId, Guid userId, JobSeekerReviewQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<ExcelFileDto>> EmployersAsync(Guid officeId, Guid userId, EmployerReviewQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<ExcelFileDto>> JobAdvertisementsAsync(Guid officeId, Guid userId, JobAdvertisementQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<ExcelFileDto>> AccountsAsync(Guid officeId, Guid userId, AccountsQueryDto query, CancellationToken ct = default);

    /// <summary>"التقارير": a summary of the office for a period (Egypt dates, both inclusive).</summary>
    Task<ServiceResult<ExcelFileDto>> ReportAsync(Guid officeId, Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

public class ExcelFileDto
{
    public byte[] Content { get; set; } = [];
    public string FileName { get; set; } = string.Empty;
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

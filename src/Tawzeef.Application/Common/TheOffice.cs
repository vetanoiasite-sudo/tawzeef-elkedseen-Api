using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Common;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): this copy serves ONE office only (مكتب القديسين), so
/// nobody picks an office anymore — not at sign-up, not on a job/commercial ad, not for packages.
/// Everywhere an office used to be chosen, the backend uses this one. The multi-office tables
/// (JobSeeker/Employer/AdvertiserOfficeApplication, per-office packages…) stay as they are, each
/// user simply has one row for this office. DbInitializer creates the office on an empty database.
/// </summary>
public static class TheOffice
{
    public const string UnavailableMessage = "مكتب التوظيف مش متاح دلوقتي، جرّب تاني بعدين.";

    /// <summary>The office (active, oldest first if a leftover second one ever exists), or null
    /// when it's been turned off.</summary>
    public static async Task<EmploymentOffice?> GetAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var offices = await uow.Repository<EmploymentOffice>().ListAsync(o => o.Status == OfficeStatus.Active, ct: ct);
        return offices.OrderBy(o => o.CreationDate).FirstOrDefault();
    }
}

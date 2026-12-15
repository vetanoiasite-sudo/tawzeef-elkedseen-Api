using Tawzeef.Application.Common;
using Tawzeef.Domain.Entities.Offices;

namespace Tawzeef.Application.Features.Offices;

internal static class OfficeMapping
{
    public static OfficeDto ToDto(this EmploymentOffice e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        ArName = e.ArName,
        Code = e.Code,
        Address = e.Address,
        Governorate = e.Governorate,
        City = e.City,
        Phone = e.Phone,
        Email = e.Email,
        PaymentContactPhone = e.PaymentContactPhone,
        WorkingHoursStart = e.WorkingHoursStart,
        WorkingHoursEnd = e.WorkingHoursEnd,
        Status = e.Status.ToString(),
        LogoUrl = FileVersion.Url($"/api/offices/{e.Id}/logo", e.LogoStorageKey),
    };

    public static PublicOfficeDto ToPublicDto(this EmploymentOffice e) => new()
    {
        Id = e.Id,
        // 2026-12-15 E2E: the sign-up office picker showed the English name while every other
        // public screen (job ads, office pages) shows the Arabic one.
        Name = string.IsNullOrWhiteSpace(e.ArName) ? e.Name : e.ArName,
        City = e.City,
        LogoUrl = FileVersion.Url($"/api/offices/{e.Id}/logo", e.LogoStorageKey),
    };
}

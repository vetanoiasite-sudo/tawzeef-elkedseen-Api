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
        Name = e.Name,
        City = e.City,
        LogoUrl = FileVersion.Url($"/api/offices/{e.Id}/logo", e.LogoStorageKey),
    };
}

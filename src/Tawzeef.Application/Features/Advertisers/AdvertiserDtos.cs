using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.Advertisers;

public class AdvertiserProfileDto
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? RepresentativeName { get; set; }
    public string? CompanyPhone { get; set; }
    public string? CompanyEmail { get; set; }
    public string? LogoUrl { get; set; }
}

public class UpdateAdvertiserProfileDto
{
    [Required(ErrorMessage = "اسم الجهة المعلنة مطلوب."), MaxLength(250, ErrorMessage = "الاسم طويل أكتر من اللازم.")]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(200, ErrorMessage = "اسم المسؤول طويل أكتر من اللازم.")]
    public string? RepresentativeName { get; set; }

    [MaxLength(30, ErrorMessage = "رقم الهاتف طويل أكتر من اللازم.")]
    public string? CompanyPhone { get; set; }

    [MaxLength(200, ErrorMessage = "البريد الإلكتروني طويل أكتر من اللازم."), EmailAddress(ErrorMessage = "البريد الإلكتروني ده غير صالح.")]
    public string? CompanyEmail { get; set; }
}

public class AdvertiserOfficeStatusDto
{
    public Guid OfficeId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string VerificationStatus { get; set; } = "NotSubmitted";
}

public class AdvertiserLogoFileDto
{
    public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

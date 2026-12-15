using System.ComponentModel.DataAnnotations;

namespace Tawzeef.Application.Features.JobAdvertisementPackages;

public class JobAdvertisementPackageDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Level { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>Null means unlimited.</summary>
    public int? CvViewLimit { get; set; }

    public int DurationDays { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Confirmed 2026-12-06: name, level and currency are fixed — the office edits price,
/// duration and the CV-view limit only.</summary>
public class UpdateJobAdvertisementPackageDto
{
    [Range(0.01, 1_000_000, ErrorMessage = "السعر لازم يكون قيمة صحيحة أكبر من صفر.")]
    public decimal Price { get; set; }

    /// <summary>Null means unlimited.</summary>
    [Range(1, 100_000, ErrorMessage = "عدد السير الذاتية لازم يكون أكبر من صفر.")]
    public int? CvViewLimit { get; set; }

    [Range(1, 365, ErrorMessage = "مدة الباقة لازم تكون بين يوم و365 يوم.")]
    public int DurationDays { get; set; }
}
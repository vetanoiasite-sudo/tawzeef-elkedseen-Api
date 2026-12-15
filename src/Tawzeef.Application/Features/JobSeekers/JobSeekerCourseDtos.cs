using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class CreateJobSeekerCourseDto
{
    [Required(ErrorMessage = "اسم الدورة مطلوب."), MaxLength(200, ErrorMessage = "اسم الدورة طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "اسم الجهة المنظمة مطلوب."), MaxLength(200, ErrorMessage = "اسم الجهة طويل أكتر من اللازم.")]
    public string Institution { get; set; } = string.Empty;

    [MaxLength(2000, ErrorMessage = "وصف اللي اتعلمته طويل أكتر من اللازم.")]
    public string? WhatLearned { get; set; }

    public JobSeekerCourseKind Kind { get; set; } = JobSeekerCourseKind.Training;

    /// <summary>1-12. Only meaningful when Kind is Training.</summary>
    public byte? AchievedMonth { get; set; }

    public short? AchievedYear { get; set; }

    /// <summary>Only meaningful when Kind is Certificate.</summary>
    [MaxLength(200, ErrorMessage = "التقدير طويل أكتر من اللازم.")]
    public string? Grade { get; set; }
}

/// <summary>Full-replace PUT, same convention as every other profile-update DTO in this
/// codebase.</summary>
public class UpdateJobSeekerCourseDto : CreateJobSeekerCourseDto;

public class JobSeekerCourseDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Institution { get; set; } = string.Empty;
    public string? WhatLearned { get; set; }
    public string Kind { get; set; } = string.Empty;
    public byte? AchievedMonth { get; set; }
    public short? AchievedYear { get; set; }
    public string? Grade { get; set; }
    public bool HasCertificate { get; set; }
    public string? CertificateFileName { get; set; }
    public DateTime CreationDate { get; set; }
}

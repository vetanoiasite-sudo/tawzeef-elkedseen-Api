using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobSeekers;

namespace Tawzeef.Application.Features.JobSeekers;

public class JobSeekerExperienceService(IUnitOfWork uow, INotificationService notificationService) : IJobSeekerExperienceService
{
    public async Task<ServiceResult<List<JobSeekerExperienceDto>>> GetMyExperiencesAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<List<JobSeekerExperienceDto>>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var experiences = await uow.Repository<JobSeekerExperience>().ListAsync(e => e.JobSeekerId == profile.Id && e.IsActive, ct: ct);
        return ServiceResult<List<JobSeekerExperienceDto>>.Success(
            experiences.OrderBy(e => e.CreationDate).Select(ToDto).ToList());
    }

    public async Task<ServiceResult<JobSeekerExperienceDto>> CreateAsync(Guid userId, CreateJobSeekerExperienceDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerExperienceDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var dateError = ValidateDates(dto);
        if (dateError is not null) return ServiceResult<JobSeekerExperienceDto>.Invalid(dateError);

        var experience = new JobSeekerExperience
        {
            Id = Guid.NewGuid(),
            JobSeekerId = profile.Id,
            CompanyName = dto.CompanyName.Trim(),
            JobTitle = dto.JobTitle.Trim(),
            Responsibilities = dto.Responsibilities?.Trim(),
            StartDate = dto.StartDate!.Value,
            EndDate = dto.EndDate,
            CreatedBy = userId,
        };
        await uow.Repository<JobSeekerExperience>().AddAsync(experience, ct);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, profile.Id, "ضاف خبرة عملية", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobSeekerExperienceDto>.Success(ToDto(experience));
    }

    public async Task<ServiceResult<JobSeekerExperienceDto>> UpdateAsync(Guid userId, Guid id, UpdateJobSeekerExperienceDto dto, CancellationToken ct = default)
    {
        var experience = await FindOwnExperienceAsync(userId, id, ct);
        if (experience is null) return ServiceResult<JobSeekerExperienceDto>.NotFound("الخبرة دي مش موجودة.");

        var dateError = ValidateDates(dto);
        if (dateError is not null) return ServiceResult<JobSeekerExperienceDto>.Invalid(dateError);

        experience.CompanyName = dto.CompanyName.Trim();
        experience.JobTitle = dto.JobTitle.Trim();
        experience.Responsibilities = dto.Responsibilities?.Trim();
        experience.StartDate = dto.StartDate!.Value;
        experience.EndDate = dto.EndDate;
        experience.ModifiedBy = userId;
        experience.ModifiedDate = DateTime.UtcNow;
        uow.Repository<JobSeekerExperience>().Update(experience);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, experience.JobSeekerId, "عدّل خبرة عملية", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobSeekerExperienceDto>.Success(ToDto(experience));
    }

    public async Task<ServiceResult> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var experience = await FindOwnExperienceAsync(userId, id, ct);
        if (experience is null) return ServiceResult.NotFound("الخبرة دي مش موجودة.");

        experience.IsActive = false;
        experience.ModifiedBy = userId;
        experience.ModifiedDate = DateTime.UtcNow;
        uow.Repository<JobSeekerExperience>().Update(experience);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, experience.JobSeekerId, "حذف خبرة عملية", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult.Success();
    }

    private async Task<JobSeekerExperience?> FindOwnExperienceAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return null;

        return await uow.Repository<JobSeekerExperience>().FindAsync(e => e.Id == id && e.JobSeekerId == profile.Id && e.IsActive, ct: ct);
    }

    /// <summary>Dates feed years-of-experience in JobMatchCalculator, so nonsense here would skew
    /// every job match — rejected up front.</summary>
    private static string? ValidateDates(CreateJobSeekerExperienceDto dto)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (dto.StartDate is not { } start) return "تاريخ البداية مطلوب.";
        if (start.Year < 1950 || start > today) return "تاريخ البداية مش صحيح.";
        if (dto.EndDate is { } end)
        {
            if (end < start) return "تاريخ النهاية لازم يكون بعد تاريخ البداية.";
            if (end > today) return "تاريخ النهاية مينفعش يكون في المستقبل.";
        }
        return null;
    }

    internal static JobSeekerExperienceDto ToDto(JobSeekerExperience e) => new()
    {
        Id = e.Id,
        CompanyName = e.CompanyName,
        JobTitle = e.JobTitle,
        Responsibilities = e.Responsibilities,
        StartDate = e.StartDate,
        EndDate = e.EndDate,
    };
}

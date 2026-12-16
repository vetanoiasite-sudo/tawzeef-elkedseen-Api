using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class JobSeekerLanguageService(IUnitOfWork uow, INotificationService notificationService) : IJobSeekerLanguageService
{
    public async Task<ServiceResult<List<JobSeekerLanguageDto>>> GetMyLanguagesAsync(Guid userId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<List<JobSeekerLanguageDto>>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var languages = await uow.Repository<JobSeekerLanguage>().ListAsync(l => l.JobSeekerId == profile.Id && l.IsActive, ct: ct);
        return ServiceResult<List<JobSeekerLanguageDto>>.Success(
            languages.OrderBy(l => l.CreationDate).Select(ToDto).ToList());
    }

    public async Task<ServiceResult<JobSeekerLanguageDto>> CreateAsync(Guid userId, CreateJobSeekerLanguageDto dto, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return ServiceResult<JobSeekerLanguageDto>.NotFound("مفيش ملف باحث عن عمل مربوط بالمستخدم ده.");

        var (otherLanguageName, error) = ResolveOtherLanguageName(dto);
        if (error is not null) return ServiceResult<JobSeekerLanguageDto>.Invalid(error);
        if (await IsDuplicateAsync(profile.Id, dto.LanguageCode, otherLanguageName, exceptId: null, ct))
            return ServiceResult<JobSeekerLanguageDto>.Conflict(DuplicateMessage);

        var language = new JobSeekerLanguage
        {
            Id = Guid.NewGuid(),
            JobSeekerId = profile.Id,
            LanguageCode = dto.LanguageCode,
            OtherLanguageName = otherLanguageName,
            ReadingLevel = dto.ReadingLevel,
            WritingLevel = dto.WritingLevel,
            ListeningLevel = dto.ListeningLevel,
            SpeakingLevel = dto.SpeakingLevel,
            CreatedBy = userId,
        };
        await uow.Repository<JobSeekerLanguage>().AddAsync(language, ct);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, language.JobSeekerId, "ضاف لغة", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobSeekerLanguageDto>.Success(ToDto(language));
    }

    public async Task<ServiceResult<JobSeekerLanguageDto>> UpdateAsync(Guid userId, Guid id, UpdateJobSeekerLanguageDto dto, CancellationToken ct = default)
    {
        var language = await FindOwnLanguageAsync(userId, id, ct);
        if (language is null) return ServiceResult<JobSeekerLanguageDto>.NotFound("اللغة دي مش موجودة.");

        var (otherLanguageName, error) = ResolveOtherLanguageName(dto);
        if (error is not null) return ServiceResult<JobSeekerLanguageDto>.Invalid(error);
        if (await IsDuplicateAsync(language.JobSeekerId, dto.LanguageCode, otherLanguageName, exceptId: language.Id, ct))
            return ServiceResult<JobSeekerLanguageDto>.Conflict(DuplicateMessage);

        language.LanguageCode = dto.LanguageCode;
        language.OtherLanguageName = otherLanguageName;
        language.ReadingLevel = dto.ReadingLevel;
        language.WritingLevel = dto.WritingLevel;
        language.ListeningLevel = dto.ListeningLevel;
        language.SpeakingLevel = dto.SpeakingLevel;
        language.ModifiedBy = userId;
        language.ModifiedDate = DateTime.UtcNow;
        uow.Repository<JobSeekerLanguage>().Update(language);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, language.JobSeekerId, "عدّل لغة", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<JobSeekerLanguageDto>.Success(ToDto(language));
    }

    public async Task<ServiceResult> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var language = await FindOwnLanguageAsync(userId, id, ct);
        if (language is null) return ServiceResult.NotFound("اللغة دي مش موجودة.");

        language.IsActive = false;
        language.ModifiedBy = userId;
        language.ModifiedDate = DateTime.UtcNow;
        uow.Repository<JobSeekerLanguage>().Update(language);
        await JobSeekerReReview.SendBackIfApprovedAsync(uow, notificationService, language.JobSeekerId, "حذف لغة", ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult.Success();
    }

    private async Task<JobSeekerLanguage?> FindOwnLanguageAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        if (profile is null) return null;

        return await uow.Repository<JobSeekerLanguage>().FindAsync(l => l.Id == id && l.JobSeekerId == profile.Id && l.IsActive, ct: ct);
    }

    private const string DuplicateMessage = "اللغة دي متضافة قبل كده — عدّل مستواها بدل ما تضيفها تاني.";

    /// <summary>Confirmed 2026-12-03: one row per language per job seeker — a duplicate double-counts
    /// nothing in matching (Any()) but shows twice to the office/employer with possibly conflicting
    /// levels. "Other" languages compare by their typed name, case-insensitively.</summary>
    private async Task<bool> IsDuplicateAsync(Guid jobSeekerId, LanguageCode code, string? otherName, Guid? exceptId, CancellationToken ct)
    {
        var existing = await uow.Repository<JobSeekerLanguage>().ListAsync(
            l => l.JobSeekerId == jobSeekerId && l.IsActive && l.LanguageCode == code && (exceptId == null || l.Id != exceptId), ct: ct);
        return code != LanguageCode.Other
            ? existing.Count > 0
            : existing.Any(l => string.Equals(l.OtherLanguageName?.Trim(), otherName, StringComparison.OrdinalIgnoreCase));
    }

    private static (string? OtherLanguageName, string? Error) ResolveOtherLanguageName(CreateJobSeekerLanguageDto dto)
    {
        if (!Enum.IsDefined(dto.LanguageCode)) return (null, "اللغة دي مش موجودة.");
        if (dto.LanguageCode != LanguageCode.Other) return (null, null);

        var name = dto.OtherLanguageName?.Trim();
        return string.IsNullOrEmpty(name) ? (null, "اكتب اسم اللغة.") : (name, null);
    }

    internal static JobSeekerLanguageDto ToDto(JobSeekerLanguage l) => new()
    {
        Id = l.Id,
        LanguageCode = l.LanguageCode.ToString(),
        OtherLanguageName = l.OtherLanguageName,
        ReadingLevel = l.ReadingLevel,
        WritingLevel = l.WritingLevel,
        ListeningLevel = l.ListeningLevel,
        SpeakingLevel = l.SpeakingLevel,
    };
}

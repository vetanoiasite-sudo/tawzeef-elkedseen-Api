using Tawzeef.Application.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Auth;
using Tawzeef.Domain.Entities.Platform;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.CvReading;

/// <summary>Reading a CV (confirmed 2026-12-16, widened 2026-12-17): the job seeker in the sign-up
/// wizard, or the data-entry clerk for a worker, uploads a CV (photo or PDF); OCR.space turns it into
/// text and <see cref="CvTextParser"/> fills every field it can find with fixed rules. The forms put
/// these in (replacing what was typed — product owner, 2026-12-17) for the person to review and
/// edit before saving. The national ID is never filled from OCR (it is the login identity and OCR
/// was seen dropping digits). Nothing is stored — the file is only read and forgotten.</summary>
public class CvReadDto
{
    public string Text { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? MobileNumber { get; set; }
    public string? Email { get; set; }
    /// <summary>"yyyy-MM-dd".</summary>
    public string? DateOfBirth { get; set; }
    /// <summary>"Male" / "Female".</summary>
    public string? Gender { get; set; }
    public string? SocialStatus { get; set; }
    public string? ConscriptionStatus { get; set; }
    public string? ConscriptionServiceRating { get; set; }
    public string? ConscriptionExemptionReason { get; set; }
    /// <summary>Exactly a governorate / city name from the app's lists.</summary>
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }
    /// <summary>Exactly a title from the fixed job-title list, with its category.</summary>
    public string? JobTitle { get; set; }
    public Guid? JobTitleCategoryId { get; set; }
    public string? CareerLevel { get; set; }
    public byte? YearsOfExperience { get; set; }
    public string? EducationLevel { get; set; }
    public string? BasicEducationStage { get; set; }
    public string? IntermediateEducationTrack { get; set; }
    public string? PostIntermediateType { get; set; }
    public string? PostIntermediateDetail { get; set; }
    public string? FacultyName { get; set; }
    public string? Specialization { get; set; }
    public string? University { get; set; }
    public int? GraduationYear { get; set; }
    public bool? HasComputerSkills { get; set; }
    public string? ComputerSkillsDetail { get; set; }
    public string? Skills { get; set; }
    public string? CareerSummary { get; set; }
    public List<CvLanguageDto> Languages { get; set; } = [];
    public List<CvExperienceDto> Experiences { get; set; } = [];
    public List<CvCourseDto> Courses { get; set; } = [];
}

public class CvLanguageDto
{
    /// <summary>A LanguageCode name, or "Other" with <see cref="OtherLanguageName"/>.</summary>
    public string LanguageCode { get; set; } = string.Empty;
    public string? OtherLanguageName { get; set; }
    /// <summary>A LanguageProficiencyLevel name, used for all four skills ("Good" when the CV gives none).</summary>
    public string Level { get; set; } = "Good";
}

/// <summary>Any part may be missing — the form marks the experience for the person to complete.</summary>
public class CvExperienceDto
{
    public string? CompanyName { get; set; }
    public string? JobTitle { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public bool IsCurrent { get; set; }
    public string? Responsibilities { get; set; }
}

public class CvCourseDto
{
    public string Title { get; set; } = string.Empty;
    public string? Institution { get; set; }
    /// <summary>"Training" / "Certificate".</summary>
    public string Kind { get; set; } = "Training";
    public int? AchievedMonth { get; set; }
    public int? AchievedYear { get; set; }
    public string? Grade { get; set; }
}

/// <summary>Turns a CV file into plain text (OCR.space in production).</summary>
public interface ICvTextReader
{
    /// <summary>The text, or an Arabic message saying why it couldn't be read.</summary>
    Task<(string? Text, string? Error)> ReadTextAsync(Stream file, string fileName, string contentType, CancellationToken ct);
}

public interface ICvReadingService
{
    /// <summary>Sign-up wizard: the account doesn't exist yet, so the caller proves a verified
    /// (still unused) registration email code instead — nobody can use the OCR quota anonymously.</summary>
    Task<ServiceResult<CvReadDto>> ReadForRegistrationAsync(string email, string otpToken, Stream file, string fileName, string contentType, long length, CancellationToken ct);

    Task<ServiceResult<CvReadDto>> ReadAsync(Stream file, string fileName, string contentType, long length, CancellationToken ct);
}

public class CvReadingService(IUnitOfWork uow, ICvTextReader reader) : ICvReadingService
{
    /// <summary>OCR.space's free plan refuses files over 1 MB; photos are shrunk in the browser
    /// before they are sent.</summary>
    public const long MaxBytes = 1024 * 1024;

    private static readonly string[] AllowedTypes = ["application/pdf", "image/jpeg", "image/png", "image/webp"];

    public async Task<ServiceResult<CvReadDto>> ReadForRegistrationAsync(string email, string otpToken, Stream file, string fileName, string contentType, long length, CancellationToken ct)
    {
        var mail = (email ?? string.Empty).Trim();
        var token = (otpToken ?? string.Empty).Trim();
        var verified = mail.Length > 0 && token.Length > 0 && await uow.Repository<OtpVerification>().FindAsync(
            o => o.Email == mail
                && o.Purpose == OtpPurpose.Registration
                && o.VerifiedToken == token
                && o.VerifiedTokenUsedAt == null
                && o.VerifiedTokenExpiresAt > DateTime.UtcNow,
            ct: ct) is not null;
        if (!verified) return ServiceResult<CvReadDto>.Invalid("لازم تأكّد البريد الإلكتروني الأول.");
        return await ReadAsync(file, fileName, contentType, length, ct);
    }

    public async Task<ServiceResult<CvReadDto>> ReadAsync(Stream file, string fileName, string contentType, long length, CancellationToken ct)
    {
        if (length <= 0) return ServiceResult<CvReadDto>.Invalid("الملف مطلوب.");
        if (!AllowedTypes.Contains((contentType ?? string.Empty).ToLowerInvariant()))
            return ServiceResult<CvReadDto>.Invalid("ارفع الـ CV صورة (JPG أو PNG) أو ملف PDF.");
        if (length > MaxBytes)
            return ServiceResult<CvReadDto>.Invalid("الملف أكبر من 1 ميجا — لو PDF، صوّر الـ CV بالموبايل وارفع الصورة بداله.");

        var (text, error) = await reader.ReadTextAsync(file, fileName, contentType!, ct);
        if (error is not null) return ServiceResult<CvReadDto>.Invalid(error);
        if (string.IsNullOrWhiteSpace(text))
            return ServiceResult<CvReadDto>.Invalid("مقدرناش نقرا أي كلام من الملف ده — جرّب صورة أوضح.");
        return ServiceResult<CvReadDto>.Success(CvTextParser.Parse(text, await LoadLookupsAsync(ct)));
    }

    private async Task<CvLookups> LoadLookupsAsync(CancellationToken ct)
    {
        var governorates = await uow.Repository<Governorate>().ListAsync(g => g.IsActive, ct: ct);
        var cities = await uow.Repository<City>().ListAsync(c => c.IsActive, ct: ct);
        var titles = await uow.Repository<JobTitleOption>().ListAsync(t => t.IsActive, ct: ct);
        return new CvLookups(
            governorates.OrderBy(g => g.DisplayOrder)
                .Select(g => new CvPlace(g.Name, cities.Where(c => c.GovernorateId == g.Id).Select(c => c.Name).ToList()))
                .ToList(),
            titles.Select(t => new CvJobTitle(t.CategoryId, t.Name)).ToList());
    }
}

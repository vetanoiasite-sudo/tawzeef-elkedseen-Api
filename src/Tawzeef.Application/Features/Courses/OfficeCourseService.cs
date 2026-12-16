using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Courses;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Courses;

/// <summary>
/// El-Kedseen, 2026-12-10 (product owner): the office's courses (OfficeCourse's doc comment). The
/// public side lists only Published courses of the one office (TheOffice) — visitors included; the
/// office side (officecourses.view / .manage) sees and edits drafts too. Publishing the first time
/// queues one "new course" notification to every approved job seeker (CourseAnnouncements).
/// </summary>
public class OfficeCourseService(IUnitOfWork uow, IFileStorage fileStorage, IConfiguration configuration) : IOfficeCourseService
{
    public const int MaxImages = 10;
    private static readonly string[] ImageTypes = ["image/jpeg", "image/png", "image/webp"];
    private const long DefaultMaxFileSizeBytes = 2 * 1024 * 1024;
    private static readonly string[] Includes = [nameof(OfficeCourse.Images)];

    // ───────────── public ─────────────

    public async Task<ServiceResult<PagedResult<OfficeCourseDto>>> ListPublicAsync(OfficeCourseQueryDto query, CancellationToken ct = default)
    {
        var office = await TheOffice.GetAsync(uow, ct);
        if (office is null) return ServiceResult<PagedResult<OfficeCourseDto>>.Success(Empty(query));
        var officeId = office.Id;
        var today = DateOnly.FromDateTime(EgyptTime.Now);

        var courses = await uow.Repository<OfficeCourse>().ListAsync(
            c => c.OfficeId == officeId && c.IsActive && c.Status == OfficeCourseStatus.Published
                && (!query.CategoryId.HasValue || c.CategoryId == query.CategoryId)
                && (!query.Mode.HasValue || c.Mode == query.Mode),
            Includes, ct);

        var filtered = courses
            .Where(c => query.IncludeEnded || !IsEnded(c, today))
            .Where(c => Matches(c, query.Search))
            // Upcoming/running first, by start date; finished ones after, latest first.
            .OrderBy(c => IsEnded(c, today))
            .ThenBy(c => IsEnded(c, today) ? DateOnly.MaxValue.DayNumber - (c.EndDate ?? c.StartDate ?? DateOnly.MinValue).DayNumber : (c.StartDate ?? DateOnly.MaxValue).DayNumber)
            .ThenByDescending(c => c.PublishedAt)
            .ToList();

        return ServiceResult<PagedResult<OfficeCourseDto>>.Success(await PageAsync(filtered, query, today, ct));
    }

    public async Task<ServiceResult<OfficeCourseDto>> GetPublicAsync(Guid id, CancellationToken ct = default)
    {
        var office = await TheOffice.GetAsync(uow, ct);
        var course = office is null ? null : await uow.Repository<OfficeCourse>().FindAsync(
            c => c.Id == id && c.OfficeId == office.Id && c.IsActive && c.Status != OfficeCourseStatus.Draft, Includes, ct);
        if (course is null) return ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.");
        return ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    public async Task<OfficeCourseImageFileDto?> GetImageAsync(Guid courseId, Guid imageId, CancellationToken ct = default)
    {
        var image = await uow.Repository<OfficeCourseImage>().FindAsync(i => i.Id == imageId && i.CourseId == courseId && i.IsActive, ct: ct);
        if (image is null) return null;
        return new OfficeCourseImageFileDto { Content = await fileStorage.OpenReadAsync(image.StorageKey, ct), ContentType = image.ContentType };
    }

    // ───────────── office ─────────────

    public async Task<ServiceResult<PagedResult<OfficeCourseDto>>> ListForOfficeAsync(Guid officeId, OfficeCourseQueryDto query, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(EgyptTime.Now);
        var courses = await uow.Repository<OfficeCourse>().ListAsync(
            c => c.OfficeId == officeId && c.IsActive && (!query.Status.HasValue || c.Status == query.Status), Includes, ct);
        var ordered = courses.Where(c => Matches(c, query.Search)).OrderByDescending(c => c.ModifiedDate ?? c.CreationDate).ToList();
        return ServiceResult<PagedResult<OfficeCourseDto>>.Success(await PageAsync(ordered, query, today, ct));
    }

    public async Task<ServiceResult<OfficeCourseDto>> GetForOfficeAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        return course is null
            ? ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.")
            : ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    public async Task<ServiceResult<OfficeCourseDto>> CreateAsync(Guid officeId, SaveOfficeCourseDto dto, CancellationToken ct = default)
    {
        var error = Validate(dto);
        if (error is not null) return ServiceResult<OfficeCourseDto>.Invalid(error);

        var course = new OfficeCourse { Id = Guid.NewGuid(), OfficeId = officeId, Status = OfficeCourseStatus.Draft };
        Apply(course, dto);
        await uow.Repository<OfficeCourse>().AddAsync(course, ct);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    public async Task<ServiceResult<OfficeCourseDto>> UpdateAsync(Guid officeId, Guid id, SaveOfficeCourseDto dto, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        if (course is null) return ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.");

        var error = Validate(dto) ?? (course.Status == OfficeCourseStatus.Published ? PublishError(dto) : null);
        if (error is not null) return ServiceResult<OfficeCourseDto>.Invalid(error);

        Apply(course, dto);
        uow.Repository<OfficeCourse>().Update(course);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    public async Task<ServiceResult<OfficeCourseDto>> PublishAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        if (course is null) return ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.");
        if (course.Status == OfficeCourseStatus.Published) return ServiceResult<OfficeCourseDto>.Conflict("الكورس منشور بالفعل.");

        var error = PublishError(course);
        if (error is not null) return ServiceResult<OfficeCourseDto>.Invalid(error);

        course.Status = OfficeCourseStatus.Published;
        course.PublishedAt ??= DateTime.UtcNow;
        uow.Repository<OfficeCourse>().Update(course);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    public Task<ServiceResult<OfficeCourseDto>> UnpublishAsync(Guid officeId, Guid id, CancellationToken ct = default) =>
        SetStatusAsync(officeId, id, OfficeCourseStatus.Draft, ct);

    public Task<ServiceResult<OfficeCourseDto>> CancelAsync(Guid officeId, Guid id, CancellationToken ct = default) =>
        SetStatusAsync(officeId, id, OfficeCourseStatus.Cancelled, ct);

    public async Task<ServiceResult> DeleteAsync(Guid officeId, Guid id, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        if (course is null) return ServiceResult.NotFound("الكورس ده مش موجود.");
        // 2026-12-16: a deleted course takes its money page with it — its payments stayed in the
        // accounts with no screen left to check or fix them. Money on it means cancel, not delete.
        if (await uow.Repository<OfficeCoursePayment>().AnyAsync(p => p.CourseId == course.Id && p.IsActive, ct))
            return ServiceResult.Conflict("الكورس ده عليه فلوس متسجلة، فمينفعش يتمسح علشان فلوسه متضيعش من الحسابات — دوس «إلغاء الكورس» بدل المسح.");

        course.IsActive = false;
        uow.Repository<OfficeCourse>().Update(course);
        await uow.SaveChangesAsync(ct);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<OfficeCourseDto>> AddImageAsync(
        Guid officeId, Guid id, Stream content, string fileName, string contentType, long size, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        if (course is null) return ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.");

        var images = course.Images.Where(i => i.IsActive).ToList();
        if (images.Count >= MaxImages) return ServiceResult<OfficeCourseDto>.Invalid($"أقصى عدد صور للكورس {MaxImages}.");
        if (!ImageTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            return ServiceResult<OfficeCourseDto>.Invalid("نوع الصورة مش مدعوم — مسموح بس JPG وPNG وWEBP.");
        var max = configuration.GetValue<long?>("Uploads:MaxFileSizeBytes") ?? DefaultMaxFileSizeBytes;
        if (size <= 0 || size > max)
            return ServiceResult<OfficeCourseDto>.Invalid($"حجم الصورة كبير — الحد الأقصى {max / (1024 * 1024)} ميجابايت.");

        var key = await fileStorage.SaveAsync(content, fileName, contentType, ct);
        await uow.Repository<OfficeCourseImage>().AddAsync(new OfficeCourseImage
        {
            Id = Guid.NewGuid(),
            CourseId = course.Id,
            StorageKey = key,
            OriginalFileName = fileName,
            ContentType = contentType,
            SortOrder = images.Count == 0 ? 0 : images.Max(i => i.SortOrder) + 1,
        }, ct);
        await uow.SaveChangesAsync(ct);
        return await GetForOfficeAsync(officeId, id, ct);
    }

    public async Task<ServiceResult<OfficeCourseDto>> DeleteImageAsync(Guid officeId, Guid id, Guid imageId, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        var image = course?.Images.FirstOrDefault(i => i.Id == imageId && i.IsActive);
        if (image is null) return ServiceResult<OfficeCourseDto>.NotFound("الصورة دي مش موجودة.");

        uow.Repository<OfficeCourseImage>().Delete(image);
        await uow.SaveChangesAsync(ct);
        await fileStorage.DeleteAsync(image.StorageKey, ct);
        return await GetForOfficeAsync(officeId, id, ct);
    }

    /// <summary>Makes this image the cover (first); the others keep their order after it.</summary>
    public async Task<ServiceResult<OfficeCourseDto>> SetCoverAsync(Guid officeId, Guid id, Guid imageId, CancellationToken ct = default)
    {
        var course = await LoadAsync(officeId, id, ct);
        var images = course?.Images.Where(i => i.IsActive).OrderBy(i => i.SortOrder).ToList() ?? [];
        var cover = images.FirstOrDefault(i => i.Id == imageId);
        if (cover is null) return ServiceResult<OfficeCourseDto>.NotFound("الصورة دي مش موجودة.");

        var order = 1;
        cover.SortOrder = 0;
        uow.Repository<OfficeCourseImage>().Update(cover);
        foreach (var image in images.Where(i => i.Id != imageId))
        {
            image.SortOrder = order++;
            uow.Repository<OfficeCourseImage>().Update(image);
        }
        await uow.SaveChangesAsync(ct);
        return await GetForOfficeAsync(officeId, id, ct);
    }

    // ───────────── helpers ─────────────

    private async Task<ServiceResult<OfficeCourseDto>> SetStatusAsync(Guid officeId, Guid id, OfficeCourseStatus status, CancellationToken ct)
    {
        var course = await LoadAsync(officeId, id, ct);
        if (course is null) return ServiceResult<OfficeCourseDto>.NotFound("الكورس ده مش موجود.");
        course.Status = status;
        uow.Repository<OfficeCourse>().Update(course);
        await uow.SaveChangesAsync(ct);
        return ServiceResult<OfficeCourseDto>.Success(await ToDtoAsync(course, ct));
    }

    private Task<OfficeCourse?> LoadAsync(Guid officeId, Guid id, CancellationToken ct) =>
        uow.Repository<OfficeCourse>().FindAsync(c => c.Id == id && c.OfficeId == officeId && c.IsActive, Includes, ct);

    private static string? Validate(SaveOfficeCourseDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Title)) return "اسم الكورس مطلوب.";
        if (dto.StartDate is { } s && dto.EndDate is { } e && e < s) return "تاريخ النهاية لازم يكون بعد تاريخ البداية.";
        if (dto.RegistrationDeadline is { } d && dto.EndDate is { } end && d > end) return "آخر ميعاد للتسجيل لازم يكون قبل نهاية الكورس.";
        if (!string.IsNullOrWhiteSpace(dto.RegistrationUrl) && !IsWebLink(dto.RegistrationUrl))
            return "لينك التسجيل لازم يبدأ بـ http:// أو https://.";
        return null;
    }

    private static string? PublishError(SaveOfficeCourseDto dto) =>
        PublishError(dto.ContactPhone, dto.RegistrationUrl, dto.Mode, dto.Location);

    private static string? PublishError(OfficeCourse c) => PublishError(c.ContactPhone, c.RegistrationUrl, c.Mode, c.Location);

    private static string? PublishError(string? phone, string? url, OfficeCourseMode mode, string? location)
    {
        if (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(url))
            return "لازم تكتب رقم تواصل أو لينك فورم التسجيل قبل ما تنشر الكورس، علشان الناس تعرف تسجل.";
        if (mode != OfficeCourseMode.Online && string.IsNullOrWhiteSpace(location))
            return "اكتب مكان الكورس (العنوان) قبل ما تنشره.";
        return null;
    }

    private static bool IsWebLink(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static void Apply(OfficeCourse c, SaveOfficeCourseDto dto)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        c.Title = dto.Title.Trim();
        c.CategoryId = dto.CategoryId;
        c.Summary = Clean(dto.Summary);
        c.Description = Clean(dto.Description);
        c.WhatYouLearn = Clean(dto.WhatYouLearn);
        c.TargetAudience = Clean(dto.TargetAudience);
        c.Requirements = Clean(dto.Requirements);
        c.InstructorName = Clean(dto.InstructorName);
        c.InstructorBio = Clean(dto.InstructorBio);
        c.Mode = dto.Mode;
        c.Location = Clean(dto.Location);
        c.StartDate = dto.StartDate;
        c.EndDate = dto.EndDate;
        c.ScheduleText = Clean(dto.ScheduleText);
        c.DurationText = Clean(dto.DurationText);
        c.RegistrationDeadline = dto.RegistrationDeadline;
        c.Price = dto.Price is > 0 ? dto.Price : null;
        c.PriceNote = Clean(dto.PriceNote);
        c.Seats = dto.Seats;
        c.HasCertificate = dto.HasCertificate;
        c.ContactPhone = Clean(dto.ContactPhone);
        c.RegistrationUrl = Clean(dto.RegistrationUrl);
    }

    private static bool IsEnded(OfficeCourse c, DateOnly today) => (c.EndDate ?? c.StartDate) is { } last && last < today;

    private static bool Matches(OfficeCourse c, string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var s = search.Trim();
        return c.Title.Contains(s, StringComparison.OrdinalIgnoreCase)
            || (c.Summary?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
            || (c.InstructorName?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static string PublicStateOf(OfficeCourse c, DateOnly today)
    {
        if (c.Status == OfficeCourseStatus.Cancelled) return "Cancelled";
        if (c.Status == OfficeCourseStatus.Draft) return "Draft";
        if (IsEnded(c, today)) return "Ended";
        if (c.StartDate is { } start && start <= today) return "Running";
        if (c.RegistrationDeadline is { } deadline && deadline < today) return "RegistrationClosed";
        return "Open";
    }

    private async Task<PagedResult<OfficeCourseDto>> PageAsync(List<OfficeCourse> all, OfficeCourseQueryDto query, DateOnly today, CancellationToken ct)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 50 ? query.PageSize : 12;
        var page = all.Skip(pageIndex * pageSize).Take(pageSize).ToList();
        var names = await CategoryNamesAsync(page, ct);
        return new PagedResult<OfficeCourseDto>
        {
            Items = page.Select(c => ToDto(c, names, today)).ToList(),
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = all.Count,
        };
    }

    private static PagedResult<OfficeCourseDto> Empty(OfficeCourseQueryDto query) =>
        new() { Items = [], PageIndex = Math.Max(query.PageIndex, 0), PageSize = query.PageSize, TotalCount = 0 };

    private async Task<OfficeCourseDto> ToDtoAsync(OfficeCourse c, CancellationToken ct) =>
        ToDto(c, await CategoryNamesAsync([c], ct), DateOnly.FromDateTime(EgyptTime.Now));

    private async Task<Dictionary<Guid, string>> CategoryNamesAsync(IEnumerable<OfficeCourse> courses, CancellationToken ct)
    {
        var ids = courses.Where(c => c.CategoryId.HasValue).Select(c => c.CategoryId!.Value).Distinct().ToList();
        return ids.Count == 0 ? [] :
            (await uow.Repository<JobCategory>().ListAsync(c => ids.Contains(c.Id), ct: ct)).ToDictionary(c => c.Id, c => c.Name);
    }

    private static OfficeCourseDto ToDto(OfficeCourse c, Dictionary<Guid, string> categoryNames, DateOnly today)
    {
        var images = c.Images.Where(i => i.IsActive).OrderBy(i => i.SortOrder)
            .Select(i => new OfficeCourseImageDto { Id = i.Id, Url = FileVersion.Url($"/api/courses/{c.Id}/images/{i.Id}", i.StorageKey)! })
            .ToList();
        return new OfficeCourseDto
        {
            Id = c.Id,
            Title = c.Title,
            CategoryId = c.CategoryId,
            CategoryName = c.CategoryId is { } cid ? categoryNames.GetValueOrDefault(cid) : null,
            Summary = c.Summary,
            Description = c.Description,
            WhatYouLearn = c.WhatYouLearn,
            TargetAudience = c.TargetAudience,
            Requirements = c.Requirements,
            InstructorName = c.InstructorName,
            InstructorBio = c.InstructorBio,
            Mode = c.Mode.ToString(),
            Location = c.Location,
            StartDate = c.StartDate,
            EndDate = c.EndDate,
            ScheduleText = c.ScheduleText,
            DurationText = c.DurationText,
            RegistrationDeadline = c.RegistrationDeadline,
            Price = c.Price,
            PriceNote = c.PriceNote,
            Seats = c.Seats,
            HasCertificate = c.HasCertificate,
            ContactPhone = c.ContactPhone,
            RegistrationUrl = c.RegistrationUrl,
            Status = c.Status.ToString(),
            PublicState = PublicStateOf(c, today),
            PublishedAt = c.PublishedAt,
            CoverImageUrl = images.FirstOrDefault()?.Url,
            Images = images,
        };
    }
}

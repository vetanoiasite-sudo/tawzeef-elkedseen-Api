using Microsoft.AspNetCore.Mvc;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Common;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Domain.Contracts;

namespace Tawzeef.Api.Controllers;

/// <summary>Self-service, RBAC_PERMISSIONS.md §2's "...own" verbs — not the office review surface
/// (that's a later, staff-facing controller using the plain jobseekers.view/.approve/... codes).</summary>
[Route("api/jobseekers")]
public class JobSeekersController(
    IJobSeekerProfileService service,
    IJobSeekerCourseService courseService,
    IJobSeekerLanguageService languageService,
    IJobSeekerExperienceService experienceService,
    IJobSeekerFollowUpService followUpService,
    ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("me")]
    [RequiresPermission("jobseekers.viewown")]
    public async Task<IActionResult> GetMyProfile(CancellationToken ct)
        => Respond(await service.GetMyProfileAsync(RequireUserId(), ct));

    [HttpPut("me")]
    [RequiresPermission("jobseekers.editown")]
    public async Task<IActionResult> UpdateMyProfile([FromBody] UpdateJobSeekerProfileDto dto, CancellationToken ct)
        => Respond(await service.UpdateMyProfileAsync(RequireUserId(), dto, ct));

    /// <summary>A notification preference, not reviewable profile content — kept separate from
    /// UpdateMyProfile so setting it never reverts an Approved office application.</summary>
    [HttpPut("me/desired-category")]
    [RequiresPermission("jobseekers.editown")]
    public async Task<IActionResult> UpdateDesiredCategory([FromBody] UpdateDesiredCategoryDto dto, CancellationToken ct)
        => Respond(await service.UpdateDesiredCategoryAsync(RequireUserId(), dto, ct));

    [HttpPost("me/documents")]
    [RequiresPermission("jobseekers.uploaddocuments")]
    public async Task<IActionResult> UploadDocument([FromForm] UploadJobSeekerDocumentRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = request.File.OpenReadStream();
        return Respond(await service.UploadDocumentAsync(
            RequireUserId(), request.DocumentType, stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }

    [HttpPost("me/submit")]
    [RequiresPermission("jobseekers.submit")]
    public async Task<IActionResult> SubmitForReview(CancellationToken ct)
        => Respond(await service.SubmitForReviewAsync(RequireUserId(), ct));

    /// <summary>The job seeker's review status at the office. El-Kedseen (2026-12-10): one office
    /// only, so this is a single row and there's no "apply to another office" anymore.</summary>
    [HttpGet("me/offices")]
    [RequiresPermission("jobseekers.viewown")]
    public async Task<IActionResult> GetMyOffices(CancellationToken ct)
        => Respond(await service.GetMyOfficeApplicationsAsync(RequireUserId(), ct));

    /// <summary>Optional profile photo — no review workflow, unlike UploadDocument. Same
    /// permission as uploading a document: there's no narrower "own photo" code catalogued.</summary>
    [HttpPost("me/photo")]
    [RequiresPermission("jobseekers.uploaddocuments")]
    public async Task<IActionResult> UploadPhoto([FromForm] UploadJobSeekerPhotoRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = request.File.OpenReadStream();
        return Respond(await service.UploadPhotoAsync(
            RequireUserId(), stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }

    /// <summary>Same "ordinary authenticated GET, no signed URL" pattern as the office's document
    /// download (OfficeJobSeekersController.DownloadDocument) — just self-scoped here.</summary>
    [HttpGet("me/photo")]
    [RequiresPermission("jobseekers.viewown")]
    public async Task<IActionResult> GetPhoto(CancellationToken ct)
    {
        var result = await service.GetPhotoAsync(RequireUserId(), ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>Lets the job seeker view/download their own already-uploaded document — the
    /// upload response never carries the file itself back.</summary>
    [HttpGet("me/documents/{id:guid}")]
    [RequiresPermission("jobseekers.viewown")]
    public async Task<IActionResult> GetDocument(Guid id, CancellationToken ct)
    {
        var result = await service.GetDocumentFileAsync(RequireUserId(), id, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>The job seeker's own course/certification history — self-reported, no review
    /// workflow (2026-11-25: replaces the earlier office-authored public Course concept).</summary>
    [HttpGet("me/courses")]
    [RequiresPermission("jobseekercourses.view")]
    public async Task<IActionResult> GetMyCourses(CancellationToken ct)
        => Respond(await courseService.GetMyCoursesAsync(RequireUserId(), ct));

    [HttpPost("me/courses")]
    [RequiresPermission("jobseekercourses.create")]
    public async Task<IActionResult> CreateCourse([FromBody] CreateJobSeekerCourseDto dto, CancellationToken ct)
        => Respond(await courseService.CreateAsync(RequireUserId(), dto, ct));

    [HttpPut("me/courses/{id:guid}")]
    [RequiresPermission("jobseekercourses.edit")]
    public async Task<IActionResult> UpdateCourse(Guid id, [FromBody] UpdateJobSeekerCourseDto dto, CancellationToken ct)
        => Respond(await courseService.UpdateAsync(RequireUserId(), id, dto, ct));

    [HttpDelete("me/courses/{id:guid}")]
    [RequiresPermission("jobseekercourses.delete")]
    public async Task<IActionResult> DeleteCourse(Guid id, CancellationToken ct)
        => Respond(await courseService.DeleteAsync(RequireUserId(), id, ct));

    [HttpPost("me/courses/{id:guid}/certificate")]
    [RequiresPermission("jobseekercourses.edit")]
    public async Task<IActionResult> UploadCourseCertificate(Guid id, [FromForm] UploadJobSeekerCourseCertificateRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new { message = "الملف مطلوب." });

        await using var stream = request.File.OpenReadStream();
        return Respond(await courseService.UploadCertificateAsync(
            RequireUserId(), id, stream, request.File.FileName, request.File.ContentType, request.File.Length, ct));
    }

    [HttpGet("me/courses/{id:guid}/certificate")]
    [RequiresPermission("jobseekercourses.view")]
    public async Task<IActionResult> GetCourseCertificate(Guid id, CancellationToken ct)
    {
        var result = await courseService.GetCertificateAsync(RequireUserId(), id, ct);
        if (!result.IsSuccess) return Respond(result);

        var file = result.Data!;
        return File(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.FileName);
    }

    /// <summary>The job seeker's own language proficiencies (خطوات التسجيل لطالب العمل.docx item
    /// 12) — same self-reported, no-review convention as the courses endpoints above.</summary>
    [HttpGet("me/languages")]
    [RequiresPermission("jobseekerlanguages.view")]
    public async Task<IActionResult> GetMyLanguages(CancellationToken ct)
        => Respond(await languageService.GetMyLanguagesAsync(RequireUserId(), ct));

    [HttpPost("me/languages")]
    [RequiresPermission("jobseekerlanguages.create")]
    public async Task<IActionResult> CreateLanguage([FromBody] CreateJobSeekerLanguageDto dto, CancellationToken ct)
        => Respond(await languageService.CreateAsync(RequireUserId(), dto, ct));

    [HttpPut("me/languages/{id:guid}")]
    [RequiresPermission("jobseekerlanguages.edit")]
    public async Task<IActionResult> UpdateLanguage(Guid id, [FromBody] UpdateJobSeekerLanguageDto dto, CancellationToken ct)
        => Respond(await languageService.UpdateAsync(RequireUserId(), id, dto, ct));

    [HttpDelete("me/languages/{id:guid}")]
    [RequiresPermission("jobseekerlanguages.delete")]
    public async Task<IActionResult> DeleteLanguage(Guid id, CancellationToken ct)
        => Respond(await languageService.DeleteAsync(RequireUserId(), id, ct));

    /// <summary>The job seeker's own work experience history — same self-reported, no-review
    /// convention as the courses/languages endpoints above.</summary>
    [HttpGet("me/experiences")]
    [RequiresPermission("jobseekerexperiences.view")]
    public async Task<IActionResult> GetMyExperiences(CancellationToken ct)
        => Respond(await experienceService.GetMyExperiencesAsync(RequireUserId(), ct));

    [HttpPost("me/experiences")]
    [RequiresPermission("jobseekerexperiences.create")]
    public async Task<IActionResult> CreateExperience([FromBody] CreateJobSeekerExperienceDto dto, CancellationToken ct)
        => Respond(await experienceService.CreateAsync(RequireUserId(), dto, ct));

    [HttpPut("me/experiences/{id:guid}")]
    [RequiresPermission("jobseekerexperiences.edit")]
    public async Task<IActionResult> UpdateExperience(Guid id, [FromBody] UpdateJobSeekerExperienceDto dto, CancellationToken ct)
        => Respond(await experienceService.UpdateAsync(RequireUserId(), id, dto, ct));

    [HttpDelete("me/experiences/{id:guid}")]
    [RequiresPermission("jobseekerexperiences.delete")]
    public async Task<IActionResult> DeleteExperience(Guid id, CancellationToken ct)
        => Respond(await experienceService.DeleteAsync(RequireUserId(), id, ct));

    /// <summary>The job seeker's own replies to the three self-report notifications
    /// (peppy-greeting-lighthouse.md) — each {id} is the Notification row's RelatedId, naming the
    /// JobSeekerOfficeApplication/HiringFollowUpReport/Interview it answers.</summary>
    [HttpPost("me/follow-up/employment-check/{id:guid}/respond")]
    [RequiresPermission("jobseekers.respondemployed")]
    public async Task<IActionResult> RespondToEmploymentCheck(Guid id, [FromBody] RespondEmploymentCheckDto dto, CancellationToken ct)
        => Respond(await followUpService.RespondToEmploymentCheckAsync(RequireUserId(), id, dto, ct));

    [HttpPost("me/follow-up/hiring-follow-up/{id:guid}/respond")]
    [RequiresPermission("hiringfollowupreports.respondown")]
    public async Task<IActionResult> RespondToHiringFollowUp(Guid id, [FromBody] RespondHiringFollowUpDto dto, CancellationToken ct)
        => Respond(await followUpService.RespondToHiringFollowUpAsync(RequireUserId(), id, dto, ct));

    [HttpPost("me/follow-up/interview/{id:guid}/feedback")]
    [RequiresPermission("interviews.respondfeedback")]
    public async Task<IActionResult> RespondToInterviewFeedback(Guid id, [FromBody] RespondInterviewFeedbackDto dto, CancellationToken ct)
        => Respond(await followUpService.RespondToInterviewFeedbackAsync(RequireUserId(), id, dto, ct));

    private Guid RequireUserId() => currentUser.Id ?? throw new UnauthorizedAccessException();
}

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Tawzeef.Api.Controllers;

/// <summary>An ASP.NET Core model-binding shape (IFormFile), so it can't live in Application —
/// BACKEND_GUIDELINES.md §9. The ad creative is required at creation time, unlike a job
/// advertisement which starts as plain text.
/// Confirmed 2026-12-03: the controller copies this into CreateCommercialAdDto by hand, so the
/// DTO's own validation attributes never ran — a 201+ char title failed in the DB as a 500 (leaving
/// the uploaded image behind) and any link scheme (javascript:, data:) was accepted. The same rules
/// now sit here, where model binding actually enforces them.</summary>
public class CreateCommercialAdRequest
{
    [Required(ErrorMessage = "لازم تختار باقة.")]
    public Guid CommercialAdPackageId { get; set; }

    [Required(ErrorMessage = "عنوان الإعلان مطلوب."), MaxLength(200, ErrorMessage = "عنوان الإعلان طويل أكتر من اللازم.")]
    public string Title { get; set; } = string.Empty;

    // [Url] accepts only http://, https:// and ftp:// — no script/data links reach the public page.
    [MaxLength(2000, ErrorMessage = "الرابط طويل أكتر من اللازم."), Url(ErrorMessage = "الرابط ده غير صالح — لازم يبدأ بـ http:// أو https://.")]
    public string? ClickThroughUrl { get; set; }

    public IFormFile Image { get; set; } = null!;
}

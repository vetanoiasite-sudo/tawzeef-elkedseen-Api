using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Suggestions;

public class CreateSuggestionDto
{
    [Required(ErrorMessage = "نص الاقتراح مطلوب."), MaxLength(4000, ErrorMessage = "نص الاقتراح طويل أكتر من اللازم.")]
    public string Content { get; set; } = string.Empty;
}

public class RespondSuggestionDto
{
    [Required(ErrorMessage = "الرد مطلوب."), MaxLength(2000, ErrorMessage = "الرد طويل أكتر من اللازم.")]
    public string OfficeNotes { get; set; } = string.Empty;
}

/// <summary>No separate detail route exists for suggestions (API_DOCUMENTATION.md §3.10's table
/// only lists the list + respond routes), so this one shape carries full Content both in "my
/// suggestions" and in the office queue/detail — unlike Complaint, which has a dedicated detail DTO.</summary>
public class SuggestionDto
{
    public Guid Id { get; set; }
    /// <summary>BUSINESS_REQUIREMENTS §11.2: the office sees the sender's type and identity (2026-12-03).</summary>
    public string SenderType { get; set; } = string.Empty;
    public string? SenderName { get; set; }
    public string Content { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? OfficeNotes { get; set; }
    public DateTime CreationDate { get; set; }
}

public class SuggestionQueryDto
{
    public SuggestionStatus? Status { get; set; }
    /// <summary>2026-12-15 (UX review): the office list's search box — OfficeListSearch.</summary>
    public string? Search { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; } = 20;
}

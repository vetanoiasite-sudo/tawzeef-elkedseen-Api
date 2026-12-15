using System.ComponentModel.DataAnnotations;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.JobSeekers;

public class RespondEmploymentCheckDto
{
    [Required(ErrorMessage = "لازم تحدد لقيت شغل ولا لأ.")]
    public bool FoundJob { get; set; }
}

public class RespondHiringFollowUpDto
{
    [Required(ErrorMessage = "لازم تحدد إنت لسه شغال ولا لأ.")]
    public bool StillEmployed { get; set; }

    [MaxLength(2000, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }
}

public class RespondInterviewFeedbackDto
{
    [Required(ErrorMessage = "لازم تحدد نتيجة المقابلة.")]
    public InterviewSeekerFeedback Outcome { get; set; }

    [MaxLength(1000, ErrorMessage = "الملاحظات طويلة أكتر من اللازم.")]
    public string? Notes { get; set; }
}

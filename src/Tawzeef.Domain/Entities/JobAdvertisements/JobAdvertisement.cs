using Tawzeef.Domain.Common;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Domain.Entities.JobAdvertisements;

/// <summary>DATABASE_DOCUMENTATION.md §5, WORKFLOWS_AND_STATE_MACHINES.md §5. City is still free
/// text (DATABASE_DOCUMENTATION.md §7.1's City lookup table is a proposed, not-yet-confirmed
/// addition) — same deviation as Employer.City/JobSeekerProfile.City. Confirmed 2026-12-02: the
/// category is picked by the employer from the fixed seeded <see cref="JobCategory"/> list (the
/// office can still correct it during review) — no more free-text/suggested categories.</summary>
public class JobAdvertisement : IEntity
{
    public Guid Id { get; set; }

    public Guid OfficeId { get; set; }
    public Guid EmployerId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Address { get; set; }

    /// <summary>Required by the create/update DTOs; nullable only for drafts that predate that —
    /// still required before <see cref="JobAdvertisementStatus.UnderReview"/> can move to Approved.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Added 2026-12-02 alongside Platform.City (the real city/markaz lookup) — City below
    /// now cascades on this instead of duplicating the governorate list itself. Plain text by
    /// name, same convention as City/Category elsewhere, not a FK.</summary>
    public string? Governorate { get; set; }
    public string? City { get; set; }

    /// <summary>The minimum salary (2026-12-03: the maximum was removed).</summary>
    public decimal? SalaryMin { get; set; }
    public int VacancyCount { get; set; } = 1;

    // ---- Job terms added 2026-12-03 (product owner). Display-only — none of these exist on the
    // job seeker, so they never affect the match. ----
    public bool StudentsAllowed { get; set; }

    /// <summary>JSON list of {shift, from, to} — Morning/Evening/FullDay/Online, several allowed.
    /// Stored as one column (display + a simple search filter only); see JobAdvertisementTerms.</summary>
    public string? WorkShiftsJson { get; set; }
    public string? Commissions { get; set; }
    public bool SocialInsurance { get; set; }
    public bool HealthInsurance { get; set; }
    public string? AnnualRaise { get; set; }
    public string? Allowances { get; set; }
    public bool TransportProvided { get; set; }
    public bool AccommodationProvided { get; set; }

    /// <summary>Bit per <see cref="DayOfWeek"/> (1 &lt;&lt; (int)day); 0 = not specified.</summary>
    public int WeeklyOffDays { get; set; }
    public string? OtherDetails { get; set; }
    public string? ComputerSkillsNote { get; set; }
    public string? LanguagesNote { get; set; }

    // ---- Requirement fields, mirroring JobSeekerProfile's own job data. Confirmed 2026-12-02:
    // they drive the match percentage (JobMatchCalculator) used for ranking and the "new matching
    // job" notification, but never block an application. Every one is optional. Language
    // requirements live in JobAdvertisementLanguageRequirement rows.
    public string? RequiredJobTitle { get; set; }
    public CareerLevel? RequiredCareerLevel { get; set; }

    /// <summary>Only kept when the category is engineering — JobAdvertisementRequirements.</summary>
    public DetailedCareerLevel? RequiredDetailedCareerLevel { get; set; }
    public bool RequiredComputerSkills { get; set; }
    public RequiredEducationLevel? RequiredEducationLevel { get; set; }

    /// <summary>2026-12-03: a range picked from a fixed list, matched as a MINIMUM (the range's
    /// lower bound) — replaces the old free number of years. NoExperience = not a requirement.</summary>
    public ExperienceRange? RequiredExperience { get; set; }
    public ConscriptionRequirement? RequiredConscription { get; set; }

    // ---- Matched requirements added 2026-12-03 — each counts only when set. ----
    public byte? RequiredAgeMin { get; set; }
    public byte? RequiredAgeMax { get; set; }

    /// <summary>Null = "الاتنين" (no requirement).</summary>
    public Gender? RequiredGender { get; set; }
    public SocialStatus? RequiredSocialStatus { get; set; }

    /// <summary>"شرط قرب السكن": when true the seeker must live in ResidenceGovernorate (and in
    /// ResidenceArea when set). When false the job's own location is display-only.</summary>
    public bool RequireNearResidence { get; set; }
    public string? ResidenceGovernorate { get; set; }
    public string? ResidenceArea { get; set; }

    /// <summary>Set once matching job seekers were notified — a re-approval after an employer
    /// edit must not notify them again.</summary>
    public DateTime? MatchNotificationsSentAt { get; set; }

    public JobAdvertisementStatus Status { get; set; } = JobAdvertisementStatus.Draft;
    public DateTime? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }

    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>Last time the employer was reminded about applicants still NotYetContacted on this
    /// ad — null means never. Only reset by a new reminder tick, never cleared; the reminder simply
    /// stops firing once no NotYetContacted applicant remains or the ad leaves Published.</summary>
    public DateTime? PendingApplicantsLastNotifiedAt { get; set; }

    /// <summary>Set once, a few days before ExpiresAt, so the employer gets one "renew before it
    /// expires" nudge — never repeated, unlike PendingApplicantsLastNotifiedAt above.</summary>
    public DateTime? ExpiryReminderSentAt { get; set; }

    /// <summary>Confirmed 2026-12-09 (product owner): an approved ad goes live right away, but if
    /// the office hasn't recorded its payment by this time (3 days after the first approval) it is
    /// stopped automatically (Status → ApprovedAwaitingPayment, off the public list) until the
    /// payment is recorded. Null once irrelevant (paid ads, ads from before approval).</summary>
    public DateTime? PaymentDueAt { get; set; }

    /// <summary>The one "pay before it stops" warning, sent about a day before PaymentDueAt.</summary>
    public DateTime? PaymentDueReminderSentAt { get; set; }

    /// <summary>When the ad was stopped for non-payment; cleared when the payment brings it back.</summary>
    public DateTime? StoppedForNonPaymentAt { get; set; }

    /// <summary>Set only on a renewal's new row — WORKFLOWS_AND_STATE_MACHINES.md §5 confirmed
    /// item 17: renewal always creates a new advertisement, never an extension of the old one.</summary>
    public Guid? RenewedFromAdvertisementId { get; set; }

    /// <summary>Which office package this ad's payment was confirmed against — reference only, for
    /// display/reporting (JobAdvertisementPackage's doc comment on why CvViewLimit below is a
    /// snapshot, not a live lookup through this id).</summary>
    public Guid? JobAdvertisementPackageId { get; set; }

    /// <summary>Snapshotted from the chosen package at ConfirmPaymentAsync — null means unlimited.
    /// A package's own CvViewLimit can change later without affecting an already-paid ad.</summary>
    public int? CvViewLimit { get; set; }

    /// <summary>Confirmed 2026-12-03 (product owner): the package terms as they were when the
    /// employer picked the package — an ad that already exists keeps this price even if the office
    /// later changes the package; only ads created (or re-packaged/renewed) after the change get the
    /// new price. Payment and expiry use these, never the package's live values. Null only on rows
    /// predating this column (then the live package is used).</summary>
    public decimal? PackagePrice { get; set; }
    public string? PackageCurrency { get; set; }
    public int? PackageDurationDays { get; set; }

    /// <summary>How many distinct applicants have had their CV unlocked so far — see
    /// ApplicantReviewService.GetCvAsync and JobApplication.CvViewedAt.</summary>
    public int CvViewsUsed { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public Guid? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
    public bool IsActive { get; set; } = true;
}

using Microsoft.Extensions.DependencyInjection;
using Tawzeef.Application.BackgroundJobs;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Advertisers;
using Tawzeef.Application.Features.AuditLog;
using Tawzeef.Application.Features.Auth;
using Tawzeef.Application.Features.CommercialAdPackages;
using Tawzeef.Application.Features.CommercialAds;
using Tawzeef.Application.Features.Cities;
using Tawzeef.Application.Features.Complaints;
using Tawzeef.Application.Features.DataEntry;
using Tawzeef.Application.Features.Employers;
using Tawzeef.Application.Features.EmployerStaff;
using Tawzeef.Application.Features.Governorates;
using Tawzeef.Application.Features.Interviews;
using Tawzeef.Application.Features.JobAdvertisementPackages;
using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Application.Features.JobSeekers;
using Tawzeef.Application.Features.JobTitles;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Application.Features.OfficeUsers;
using Tawzeef.Application.Features.Offices;
using Tawzeef.Application.Features.PlatformSettings;
using Tawzeef.Application.Features.PublicJobs;
using Tawzeef.Application.Features.Refunds;
using Tawzeef.Application.Features.Suggestions;

namespace Tawzeef.Application.DependencyInjection;

public static class ApplicationDI
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IOfficeService, OfficeService>();
        services.AddScoped<IJobSeekerProfileService, JobSeekerProfileService>();
        services.AddScoped<Features.CvReading.ICvReadingService, Features.CvReading.CvReadingService>();
        services.AddScoped<IJobSeekerCourseService, JobSeekerCourseService>();
        services.AddScoped<IJobSeekerLanguageService, JobSeekerLanguageService>();
        services.AddScoped<IJobSeekerExperienceService, JobSeekerExperienceService>();
        services.AddScoped<IJobSeekerReviewService, JobSeekerReviewService>();
        services.AddScoped<IJobSeekerFollowUpService, JobSeekerFollowUpService>();
        services.AddScoped<IEmployerProfileService, EmployerProfileService>();
        services.AddScoped<IEmployerReviewService, EmployerReviewService>();
        services.AddScoped<IEmployerFollowUpService, EmployerFollowUpService>();
        services.AddScoped<IComplaintService, ComplaintService>();
        services.AddScoped<IComplaintReviewService, ComplaintReviewService>();
        services.AddScoped<IOfficeUserService, OfficeUserService>();
        services.AddScoped<IOfficeUserProfileService, OfficeUserProfileService>();
        services.AddScoped<IJobAdvertisementService, JobAdvertisementService>();
        services.AddScoped<IJobAdvertisementReviewService, JobAdvertisementReviewService>();
        services.AddScoped<IJobAdvertisementPackageService, JobAdvertisementPackageService>();
        services.AddScoped<IJobApplicationService, JobApplicationService>();
        services.AddScoped<IApplicantReviewService, ApplicantReviewService>();
        services.AddScoped<IPublicJobSearchService, PublicJobSearchService>();
        services.AddScoped<IInterviewService, InterviewService>();
        services.AddScoped<IHiringFollowUpService, HiringFollowUpService>();
        services.AddScoped<IApplicantEvaluationService, ApplicantEvaluationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ISuggestionService, SuggestionService>();
        services.AddScoped<ISuggestionReviewService, SuggestionReviewService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IPlatformSettingsService, PlatformSettingsService>();
        services.AddScoped<IGovernorateService, GovernorateService>();
        services.AddScoped<ICityService, CityService>();
        services.AddScoped<IJobTitleService, JobTitleService>();
        services.AddScoped<IAccountsService, AccountsService>();
        services.AddScoped<Features.Courses.IOfficeCourseService, Features.Courses.OfficeCourseService>();
        services.AddScoped<Features.Courses.IOfficeCoursePaymentService, Features.Courses.OfficeCoursePaymentService>();
        services.AddScoped<Features.Exports.IOfficeExportService, Features.Exports.OfficeExportService>();
        services.AddScoped<IAdvertiserProfileService, AdvertiserProfileService>();
        services.AddScoped<ICommercialAdPackageService, CommercialAdPackageService>();
        services.AddScoped<ICommercialAdService, CommercialAdService>();
        services.AddScoped<ICommercialAdReviewService, CommercialAdReviewService>();
        services.AddScoped<IAdvertisementRefundService, AdvertisementRefundService>();
        services.AddScoped<IDataEntryService, DataEntryService>();
        services.AddScoped<IEmployerStaffService, EmployerStaffService>();
        services.AddScoped<Features.CvTopUps.ICvTopUpService, Features.CvTopUps.CvTopUpService>();
        services.AddScoped<IApplicationFlowService, ApplicationFlowService>();
        services.AddHostedService<FollowUpNotificationService>();
        services.AddHostedService<UnpaidJobAdvertisementService>();
        // El-Kedseen 2026-12-10: the "new course" notifications (CourseAnnouncements).
        services.AddHostedService<CourseAnnouncementService>();
        return services;
    }
}

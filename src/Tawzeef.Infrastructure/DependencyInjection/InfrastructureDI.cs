using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Identity;
using Tawzeef.Infrastructure.Authentication;
using Tawzeef.Infrastructure.Authorization;
using Tawzeef.Infrastructure.BackgroundJobs;
using Tawzeef.Infrastructure.CvParsing;
using Tawzeef.Infrastructure.Identity;
using Tawzeef.Infrastructure.Notifications;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Infrastructure.Storage;
using Tawzeef.Infrastructure.Persistence.Initializers;
using Tawzeef.Infrastructure.Persistence.Interceptors;

namespace Tawzeef.Infrastructure.DependencyInjection;

public static class InfrastructureDI
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<AuditStampingInterceptor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"));
            options.AddInterceptors(sp.GetRequiredService<AuditStampingInterceptor>());
        });

        services.AddIdentityCore<ApplicationUser>(options =>
        {
            // Office staff/SuperAdmin accounts never collect an email, so Identity can't enforce
            // uniqueness globally — JobSeeker/Employer email uniqueness is checked manually in
            // AuthService.RegisterJobSeekerAsync/RegisterEmployerAsync instead (AuthDtos.cs).
            options.User.RequireUniqueEmail = false;
            options.Password.RequiredLength = 8;
            // Confirmed 2026-12-16: 8+ characters with a letter and a digit (Arabic or English) — no
            // uppercase/lowercase/symbol rules any more; they were too hard for job seekers and the
            // forms never told anyone about them. The letter rule is LetterPasswordValidator.
            options.Password.RequireDigit = true;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireNonAlphanumeric = false;
            // Confirmed 2026-12-03: password guessing on /api/auth/login was unlimited — 5 wrong
            // passwords lock the account for 15 minutes (AuthService.LoginAsync drives the counter).
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
            .AddEntityFrameworkStores<AppDbContext>()
            // Confirmed 2026-11-29: every user-facing message in this app is simple Egyptian-
            // colloquial Arabic — without this, a weak password/duplicate email at registration
            // or staff-invite-accept time surfaces Identity's own hardcoded English straight
            // through (ArabicIdentityErrorDescriber's own doc comment).
            .AddErrorDescriber<ArabicIdentityErrorDescriber>()
            .AddPasswordValidator<LetterPasswordValidator>();

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IDbInitializer, DbInitializer>();
        services.AddScoped<IPermissionChecker, PermissionChecker>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<ICvParser, CvParser>();
        services.AddSingleton<IExcelBuilder, Excel.ClosedXmlExcelBuilder>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<IOtpSender, DevLogOtpSender>();

        // Real SMTP once Smtp:Host is configured (any environment) — otherwise keep logging
        // instead of the request failing on an unconfigured SmtpClient.
        if (string.IsNullOrWhiteSpace(configuration["Smtp:Host"]))
            services.AddScoped<IEmailSender, DevLogEmailSender>();
        else
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddHostedService<JobAdvertisementExpiryService>();
        services.AddHostedService<CommercialAdExpiryService>();

        return services;
    }
}

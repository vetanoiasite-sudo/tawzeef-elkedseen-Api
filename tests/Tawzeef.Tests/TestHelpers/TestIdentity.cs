using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Identity;
using Tawzeef.Infrastructure.Identity;
using Tawzeef.Infrastructure.Persistence;

namespace Tawzeef.Tests.TestHelpers;

/// <summary>A real UserManager over the in-memory AppDbContext — for services that look users up
/// or create accounts (no DI container).</summary>
public static class TestIdentity
{
    public static UserManager<ApplicationUser> UserManager(AppDbContext context)
    {
        var options = Options.Create(new IdentityOptions());
        options.Value.User.RequireUniqueEmail = false;
        options.Value.Password.RequiredLength = 8;
        // Same rules as InfrastructureDI (2026-12-16): 8+ characters, a digit, a letter (any script).
        options.Value.Password.RequireUppercase = false;
        options.Value.Password.RequireLowercase = false;
        options.Value.Password.RequireNonAlphanumeric = false;
        return new UserManager<ApplicationUser>(
            new UserOnlyStore<ApplicationUser, AppDbContext, Guid>(context),
            options,
            new PasswordHasher<ApplicationUser>(),
            [new UserValidator<ApplicationUser>()],
            [new PasswordValidator<ApplicationUser>(), new LetterPasswordValidator()],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);
    }

    public static ApplicationUser AddUser(AppDbContext context, string fullName, string? email = null)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email ?? Guid.NewGuid().ToString("N"),
            NormalizedUserName = (email ?? Guid.NewGuid().ToString("N")).ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email?.ToUpperInvariant(),
            FullName = fullName,
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        context.Users.Add(user);
        return user;
    }
}

/// <summary>Records every email instead of sending it.</summary>
public class RecordingEmailSender : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];

    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        Sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
}

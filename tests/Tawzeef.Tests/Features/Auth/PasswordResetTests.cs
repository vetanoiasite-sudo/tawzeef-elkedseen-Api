using Tawzeef.Application.Features.Auth;
using Tawzeef.Domain.Entities.Auth;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Auth;

/// <summary>2026-12-16: forgot-password used to remove the old password before checking the new
/// one, so a refused new password left the account with no password at all.</summary>
public class PasswordResetTests
{
    private const string Email = "reset.test@example.com";
    private const string OldPassword = "OldPass2026";
    private const string Token = "verified-reset-token";

    private static async Task<(AuthService Service, Microsoft.AspNetCore.Identity.UserManager<ApplicationUser> Users, AppDbContext Context)> ArrangeAsync()
    {
        var context = InMemoryDbContextFactory.Create();
        var users = TestIdentity.UserManager(context);
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = Email, Email = Email, FullName = "Reset Test" };
        var created = await users.CreateAsync(user, OldPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        context.Set<OtpVerification>().Add(new OtpVerification
        {
            Id = Guid.NewGuid(),
            Email = Email,
            CodeHash = "x",
            Purpose = OtpPurpose.PasswordReset,
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            ConsumedAt = DateTime.UtcNow,
            VerifiedToken = Token,
            VerifiedTokenExpiresAt = DateTime.UtcNow.AddMinutes(15),
        });
        await context.SaveChangesAsync();
        var service = new AuthService(new UnitOfWork(context), users, null!, new RecordingEmailSender(), null!);
        return (service, users, context);
    }

    [Theory]
    [InlineData("abcdefgh")]   // no digit
    [InlineData("12345678")]   // no letter
    [InlineData("abc123")]     // too short
    public async Task Weak_new_password_is_refused_and_the_old_one_still_works(string weak)
    {
        var (service, users, context) = await ArrangeAsync();

        var result = await service.ResetPasswordAsync(new ResetPasswordDto { Email = Email, OtpToken = Token, NewPassword = weak });

        Assert.False(result.IsSuccess);
        var user = (await users.FindByEmailAsync(Email))!;
        Assert.NotNull(user.PasswordHash);
        Assert.True(await users.CheckPasswordAsync(user, OldPassword));
        Assert.Null(context.Set<OtpVerification>().Single().VerifiedTokenUsedAt);
    }

    [Theory]
    [InlineData("NewPass2027")]
    [InlineData("كلمةسر2027")]  // Arabic letters count as letters
    public async Task Valid_new_password_replaces_the_old_one_and_uses_up_the_token(string newPassword)
    {
        var (service, users, context) = await ArrangeAsync();

        var result = await service.ResetPasswordAsync(new ResetPasswordDto { Email = Email, OtpToken = Token, NewPassword = newPassword });

        Assert.True(result.IsSuccess, string.Join("; ", result.ErrorMessages));
        var user = (await users.FindByEmailAsync(Email))!;
        Assert.True(await users.CheckPasswordAsync(user, newPassword));
        Assert.False(await users.CheckPasswordAsync(user, OldPassword));
        Assert.NotNull(context.Set<OtpVerification>().Single().VerifiedTokenUsedAt);

        var again = await service.ResetPasswordAsync(new ResetPasswordDto { Email = Email, OtpToken = Token, NewPassword = "Another2028" });
        Assert.False(again.IsSuccess);
    }
}

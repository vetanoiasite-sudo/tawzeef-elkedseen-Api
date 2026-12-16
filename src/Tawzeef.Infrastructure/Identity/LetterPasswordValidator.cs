using Microsoft.AspNetCore.Identity;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Infrastructure.Identity;

/// <summary>2026-12-16: a password needs at least one letter — Arabic or English, so
/// char.IsLetter rather than Identity's RequireLowercase/RequireUppercase (a-z/A-Z only). Goes with
/// the digit + 8-character rules in InfrastructureDI and the frontend's newPasswordSchema.</summary>
public class LetterPasswordValidator : IPasswordValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
        => Task.FromResult(password is not null && password.Any(char.IsLetter)
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordRequiresLetter",
                Description = "كلمة المرور لازم يكون فيها حرف واحد على الأقل.",
            }));
}

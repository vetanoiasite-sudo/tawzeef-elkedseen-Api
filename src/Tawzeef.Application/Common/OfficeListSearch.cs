using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Common;

/// <summary>Confirmed 2026-12-15 (UX review, product owner): every office list (job seekers,
/// employers, job ads, commercial ads, complaints, suggestions) gets one search box — before this
/// the office had to page through everything to find the person on the phone. Shared bits.</summary>
public static class OfficeListSearch
{
    /// <summary>The trimmed search text, or null when there is nothing to search for.</summary>
    public static string? Clean(string? search) => string.IsNullOrWhiteSpace(search) ? null : search.Trim();

    /// <summary>Accounts whose name or email contains the text, or whose mobile is the number typed
    /// (in any spelling — EgyptianMobile).</summary>
    public static async Task<List<Guid>> MatchingUserIdsAsync(IUnitOfWork uow, string search, CancellationToken ct)
    {
        var mobile = EgyptianMobile.Normalize(search);
        var users = await uow.Repository<ApplicationUser>().ListAsync(
            u => u.FullName.Contains(search)
                || (u.Email != null && u.Email.Contains(search))
                || (mobile != null && u.PhoneNumber == mobile),
            ct: ct);
        return users.Select(u => u.Id).ToList();
    }
}

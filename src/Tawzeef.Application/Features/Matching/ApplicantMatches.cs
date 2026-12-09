using Tawzeef.Application.Features.JobAdvertisements;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobSeekers;

namespace Tawzeef.Application.Features.Matching;

/// <summary>2026-12-09: how well each applicant fits the ad they applied to — JobMatchCalculator
/// over the applicant's own profile, languages and experiences (active rows only).</summary>
public static class ApplicantMatches
{
    public static async Task<Dictionary<Guid, JobMatchResult>> CalculateAsync(
        IUnitOfWork uow, JobAdvertisement ad, IEnumerable<Guid> jobSeekerIds, CancellationToken ct = default)
    {
        var ids = jobSeekerIds.Distinct().ToList();
        if (ids.Count == 0) return [];

        var profiles = await uow.Repository<JobSeekerProfile>().ListAsync(p => ids.Contains(p.Id), ct: ct);
        var languages = (await uow.Repository<JobSeekerLanguage>().ListAsync(l => ids.Contains(l.JobSeekerId) && l.IsActive, ct: ct))
            .ToLookup(l => l.JobSeekerId);
        var experiences = (await uow.Repository<JobSeekerExperience>().ListAsync(e => ids.Contains(e.JobSeekerId) && e.IsActive, ct: ct))
            .ToLookup(e => e.JobSeekerId);
        var adLanguages = await JobAdvertisementRequirements.LoadLanguagesAsync(uow, ad.Id, ct);

        return profiles.ToDictionary(
            p => p.Id,
            p => JobMatchCalculator.Calculate(ad, adLanguages, p, languages[p.Id].ToList(), experiences[p.Id].ToList()));
    }
}

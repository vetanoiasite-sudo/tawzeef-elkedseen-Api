using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Complaints;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Complaints;

public class ComplaintService(IUnitOfWork uow) : IComplaintService
{
    public async Task<ServiceResult<ComplaintDto>> CreateAsync(Guid userId, CreateComplaintDto dto, CancellationToken ct = default)
    {
        var jobSeeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        var employer = jobSeeker is null ? await EmployerAccounts.FindForUserAsync(uow, userId, ct) : null;
        if (jobSeeker is null && employer is null)
            return ServiceResult<ComplaintDto>.Forbidden("لازم تكون باحث عن عمل أو صاحب عمل عشان تقدّم شكوى.");

        // Confirmed 2026-12-03 (product owner): only a party the sender really dealt with — and the
        // complaint goes to the office where that happened, not the subject's first office.
        var options = await BuildSubjectOptionsAsync(jobSeeker, employer, ct);
        var match = options.FirstOrDefault(o =>
            o.SubjectType == dto.SubjectType.ToString() && o.SubjectId == dto.SubjectId
            && (dto.OfficeId is null || o.OfficeId == dto.OfficeId));
        if (match is null)
            return ServiceResult<ComplaintDto>.Invalid("تقدر تشتكي بس من طرف اتعاملت معاه فعلًا من خلال المنصة.");
        var officeId = match.OfficeId;
        var subjectName = match.SubjectName;

        var complaint = new Complaint
        {
            Id = Guid.NewGuid(),
            OfficeId = officeId,
            SubmittedByUserId = userId,
            SenderType = jobSeeker is not null ? ComplaintSenderType.JobSeeker : ComplaintSenderType.Employer,
            SubjectType = dto.SubjectType,
            SubjectId = dto.SubjectId,
            ComplaintText = dto.ComplaintText.Trim(),
        };
        await uow.Repository<Complaint>().AddAsync(complaint, ct);
        await uow.SaveChangesAsync(ct);

        return ServiceResult<ComplaintDto>.Success(complaint.ToDto(subjectName));
    }

    public async Task<ServiceResult<List<ComplaintSubjectOptionDto>>> ListSubjectOptionsAsync(Guid userId, CancellationToken ct = default)
    {
        var jobSeeker = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.UserId == userId, ct: ct);
        var employer = jobSeeker is null ? await EmployerAccounts.FindForUserAsync(uow, userId, ct) : null;
        if (jobSeeker is null && employer is null)
            return ServiceResult<List<ComplaintSubjectOptionDto>>.Forbidden("الشكاوى متاحة للباحثين عن عمل وأصحاب العمل بس.");
        return ServiceResult<List<ComplaintSubjectOptionDto>>.Success(await BuildSubjectOptionsAsync(jobSeeker, employer, ct));
    }

    /// <summary>The relationship is a job application: seeker ↔ the employer of the ad, at the ad's
    /// office. One option per (other party, office).</summary>
    private async Task<List<ComplaintSubjectOptionDto>> BuildSubjectOptionsAsync(
        JobSeekerProfile? jobSeeker, Employer? employer, CancellationToken ct)
    {
        List<JobApplication> applications;
        List<JobAdvertisement> ads;
        if (jobSeeker is not null)
        {
            applications = [.. await uow.Repository<JobApplication>().ListAsync(a => a.JobSeekerId == jobSeeker.Id, ct: ct)];
            var adIds = applications.Select(a => a.JobAdvertisementId).Distinct().ToList();
            ads = adIds.Count == 0 ? [] : [.. await uow.Repository<JobAdvertisement>().ListAsync(a => adIds.Contains(a.Id), ct: ct)];
        }
        else
        {
            ads = [.. await uow.Repository<JobAdvertisement>().ListAsync(a => a.EmployerId == employer!.Id, ct: ct)];
            var adIds = ads.Select(a => a.Id).ToList();
            applications = adIds.Count == 0 ? [] : [.. await uow.Repository<JobApplication>().ListAsync(a => adIds.Contains(a.JobAdvertisementId), ct: ct)];
        }
        if (applications.Count == 0) return [];

        var adsById = ads.ToDictionary(a => a.Id);
        var officeIds = ads.Select(a => a.OfficeId).Distinct().ToList();
        var officeNames = (await uow.Repository<EmploymentOffice>().ListAsync(o => officeIds.Contains(o.Id), ct: ct))
            .ToDictionary(o => o.Id, o => o.ArName ?? o.Name);

        Dictionary<Guid, string> subjectNames;
        if (jobSeeker is not null)
        {
            var employerIds = ads.Select(a => a.EmployerId).Distinct().ToList();
            subjectNames = (await uow.Repository<Employer>().ListAsync(e => employerIds.Contains(e.Id), ct: ct))
                .ToDictionary(e => e.Id, e => e.DisplayName);
        }
        else
        {
            var seekerIds = applications.Select(a => a.JobSeekerId).Distinct().ToList();
            subjectNames = (await uow.Repository<JobSeekerProfile>().ListAsync(p => seekerIds.Contains(p.Id), ct: ct))
                .ToDictionary(p => p.Id, p => p.FullName);
        }

        return applications
            .Where(a => adsById.ContainsKey(a.JobAdvertisementId))
            .Select(a => (App: a, Ad: adsById[a.JobAdvertisementId]))
            .GroupBy(x => (SubjectId: jobSeeker is not null ? x.Ad.EmployerId : x.App.JobSeekerId, x.Ad.OfficeId))
            .Where(g => subjectNames.ContainsKey(g.Key.SubjectId))
            .Select(g => new ComplaintSubjectOptionDto
            {
                SubjectType = (jobSeeker is not null ? ComplaintSubjectType.Employer : ComplaintSubjectType.JobSeeker).ToString(),
                SubjectId = g.Key.SubjectId,
                SubjectName = subjectNames[g.Key.SubjectId],
                OfficeId = g.Key.OfficeId,
                OfficeName = officeNames.GetValueOrDefault(g.Key.OfficeId, string.Empty),
                JobTitles = g.Select(x => x.Ad.Title).Distinct().ToList(),
            })
            .OrderBy(o => o.SubjectName)
            .ToList();
    }

    public async Task<ServiceResult<PagedResult<ComplaintDto>>> ListMineAsync(
        Guid userId, int pageIndex, int pageSize, CancellationToken ct = default)
    {
        pageIndex = Math.Max(pageIndex, 0);
        pageSize = pageSize is > 0 and <= 100 ? pageSize : 20;

        // 2026-12-08: the company's complaints, whoever in the company sent them.
        var senderIds = await EmployerAccounts.SenderIdsForUserAsync(uow, userId, ct);
        var page = await uow.Repository<Complaint>().PageAsync(
            pageIndex, pageSize, c => senderIds.Contains(c.SubmittedByUserId), orderBy: c => c.CreationDate, descending: true, ct: ct);
        var names = await ComplaintSubjectResolver.ResolveNamesAsync(uow, page.Items, ct);

        return ServiceResult<PagedResult<ComplaintDto>>.Success(new PagedResult<ComplaintDto>
        {
            Items = page.Items.Select(c => c.ToDto(names.GetValueOrDefault(c.SubjectId, string.Empty))).ToList(),
            PageIndex = page.PageIndex,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
        });
    }
}

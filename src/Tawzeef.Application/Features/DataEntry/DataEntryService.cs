using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.JobApplications;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Application.Features.PublicJobs;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Domain.Identity;

namespace Tawzeef.Application.Features.DataEntry;

public interface IDataEntryService
{
    Task<ServiceResult<CreatedDataEntryWorkerDto>> CreateWorkerAsync(Guid officeId, Guid staffUserId, CreateDataEntryWorkerDto dto, CancellationToken ct = default);
    Task<ServiceResult<PagedResult<DataEntryWorkerListItemDto>>> ListWorkersAsync(Guid officeId, DataEntryWorkerQueryDto query, CancellationToken ct = default);
    Task<ServiceResult<DataEntryWorkerDto>> GetWorkerAsync(Guid officeId, Guid profileId, CancellationToken ct = default);

    /// <summary>The worker's account id, if the worker was registered by this office.</summary>
    Task<ServiceResult<Guid>> ResolveWorkerUserIdAsync(Guid officeId, Guid profileId, CancellationToken ct = default);

    Task LogActivityAsync(Guid officeId, Guid profileId, Guid staffUserId, string action, CancellationToken ct = default);

    Task<ServiceResult<PagedResult<JobListItemDto>>> RecommendedJobsAsync(Guid officeId, Guid profileId, int pageIndex, int pageSize, CancellationToken ct = default);

    Task<ServiceResult<List<ApplyForWorkerResultDto>>> ApplyAsync(Guid officeId, Guid staffUserId, ApplyForWorkersDto dto, CancellationToken ct = default);
}

/// <summary>Office data entry (confirmed 2026-12-08): staff register job seekers who can't create
/// an account themselves — illiterate workers and the like — with everything a normal job seeker
/// enters. The worker gets a normal JobSeekerProfile (EnteredByOfficeId set) that goes through the
/// usual reviewer; signs in with their national ID; their notifications go to the office's
/// data-entry staff (NotificationService.CreateAsync); and staff apply to jobs on their behalf.
/// Any data-entry staff of the office may manage any of its workers — DataEntryActivity records
/// who did what.</summary>
public class DataEntryService(
    IUnitOfWork uow,
    UserManager<ApplicationUser> userManager,
    IEmailSender emailSender,
    INotificationService notificationService,
    IPublicJobSearchService jobSearchService,
    IJobApplicationService jobApplicationService) : IDataEntryService
{
    public const string ManagePermission = "dataentry.edit";

    public async Task<ServiceResult<CreatedDataEntryWorkerDto>> CreateWorkerAsync(
        Guid officeId, Guid staffUserId, CreateDataEntryWorkerDto dto, CancellationToken ct = default)
    {
        var office = await uow.Repository<EmploymentOffice>().FindAsync(o => o.Id == officeId && o.Status == OfficeStatus.Active, ct: ct);
        if (office is null) return ServiceResult<CreatedDataEntryWorkerDto>.Invalid("المكتب مش فعّال.");

        // 2026-12-15: Egyptian mobile only, stored as "01XXXXXXXXX" (EgyptianMobile).
        var phoneNumber = EgyptianMobile.Normalize(dto.MobileNumber);
        if (phoneNumber is null) return ServiceResult<CreatedDataEntryWorkerDto>.Invalid(EgyptianMobile.InvalidMessage);
        var nationalId = dto.NationalId.Trim();
        // Same uniqueness rules as self-registration (AuthService.RegisterJobSeekerAsync).
        if (await userManager.FindByNameAsync(phoneNumber) is not null
            || await uow.Repository<ApplicationUser>().AnyAsync(u => u.PhoneNumber == phoneNumber, ct))
            return ServiceResult<CreatedDataEntryWorkerDto>.Conflict("رقم الموبايل ده متسجل بحساب تاني بالفعل.");
        if (await uow.Repository<JobSeekerProfile>().AnyAsync(p => p.NationalId == nationalId, ct))
            return ServiceResult<CreatedDataEntryWorkerDto>.Conflict("الرقم القومي ده متسجل بالفعل.");

        var password = GeneratePassword();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = phoneNumber,
            PhoneNumber = phoneNumber,
            FullName = dto.FullName.Trim(),
            // Accepted by the office staff member on the worker's behalf (2026-12-08).
            AcceptedTermsAt = DateTime.UtcNow,
        };
        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
            return ServiceResult<CreatedDataEntryWorkerDto>.Invalid(createResult.Errors.Select(e => e.Description));

        var profile = new JobSeekerProfile
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            FullName = user.FullName,
            NationalId = nationalId,
            MobileNumber = phoneNumber,
            EnteredByOfficeId = officeId,
            EnteredByUserId = staffUserId,
        };
        await uow.Repository<JobSeekerProfile>().AddAsync(profile, ct);
        await uow.Repository<JobSeekerOfficeApplication>().AddAsync(new JobSeekerOfficeApplication
        {
            Id = Guid.NewGuid(),
            JobSeekerId = profile.Id,
            OfficeId = officeId,
            ReviewStatus = JobSeekerReviewStatus.Draft,
        }, ct);
        await uow.Repository<DataEntryActivity>().AddAsync(new DataEntryActivity
        {
            Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = profile.Id, UserId = staffUserId, Action = "سجّل العامل",
        }, ct);
        await uow.SaveChangesAsync(ct);

        // Credentials go by email only (never into an in-app notification row) to the staff member
        // who registered the worker + every data-entry staff member of the office — not مدير
        // الخدمة, who isn't data entry (2026-12-08).
        var staff = await userManager.FindByIdAsync(staffUserId.ToString());
        var recipients = (await notificationService.ListOfficeMembersWithPermissionAsync(officeId, [ManagePermission], ct, includeFullAccess: false))
            .Append(staffUserId).Distinct();
        foreach (var recipientId in recipients)
        {
            var recipient = await userManager.FindByIdAsync(recipientId.ToString());
            if (string.IsNullOrWhiteSpace(recipient?.Email)) continue;
            await emailSender.SendAsync(recipient.Email, $"بيانات دخول العامل {user.FullName} — توظيف",
                $"تم تسجيل العامل \"{user.FullName}\" على منصة توظيف بواسطة {staff?.FullName}.\n\n" +
                $"بيانات الدخول:\nالرقم القومي: {nationalId}\nكلمة المرور: {password}\n\n" +
                "سلّم البيانات دي للعامل، وكل إشعاراته هتوصل لموظفين الداتا إنتري في المكتب.",
                ct);
        }

        return ServiceResult<CreatedDataEntryWorkerDto>.Success(new CreatedDataEntryWorkerDto
        {
            ProfileId = profile.Id, UserId = user.Id, InitialPassword = password,
        });
    }

    public async Task<ServiceResult<PagedResult<DataEntryWorkerListItemDto>>> ListWorkersAsync(
        Guid officeId, DataEntryWorkerQueryDto query, CancellationToken ct = default)
    {
        var pageIndex = Math.Max(query.PageIndex, 0);
        var pageSize = query.PageSize is > 0 and <= 200 ? query.PageSize : 20;
        var search = query.Search?.Trim();

        var page = await uow.Repository<JobSeekerProfile>().PageAsync(
            pageIndex, pageSize,
            p => p.EnteredByOfficeId == officeId
                && (string.IsNullOrEmpty(search) || p.FullName.Contains(search) || p.NationalId.Contains(search) || p.MobileNumber.Contains(search)),
            orderBy: p => p.CreationDate, descending: true, ct: ct);

        var items = await ToListItemsAsync(officeId, page.Items, query.JobAdvertisementId, ct);
        return ServiceResult<PagedResult<DataEntryWorkerListItemDto>>.Success(new PagedResult<DataEntryWorkerListItemDto>
        {
            Items = items, PageIndex = page.PageIndex, PageSize = page.PageSize, TotalCount = page.TotalCount,
        });
    }

    public async Task<ServiceResult<DataEntryWorkerDto>> GetWorkerAsync(Guid officeId, Guid profileId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == profileId && p.EnteredByOfficeId == officeId, ct: ct);
        if (profile is null) return ServiceResult<DataEntryWorkerDto>.NotFound("العامل ده مش متسجل من مكتبك.");

        var item = (await ToListItemsAsync(officeId, [profile], null, ct))[0];
        var activities = (await uow.Repository<DataEntryActivity>().ListAsync(a => a.JobSeekerId == profile.Id, ct: ct))
            .OrderByDescending(a => a.At).ToList();
        var names = await LoadNamesAsync(activities.Select(a => a.UserId), ct);

        var dto = new DataEntryWorkerDto
        {
            ProfileId = item.ProfileId, UserId = item.UserId, FullName = item.FullName, NationalId = item.NationalId,
            MobileNumber = item.MobileNumber, ReviewStatus = item.ReviewStatus, IsEmployed = item.IsEmployed,
            EnteredByName = item.EnteredByName, CreatedAt = item.CreatedAt,
            LastActivityByName = item.LastActivityByName, LastActivityAt = item.LastActivityAt,
            Activities = activities.Select(a => new DataEntryActivityDto { Action = a.Action, ByName = names.GetValueOrDefault(a.UserId), At = a.At }).ToList(),
        };
        return ServiceResult<DataEntryWorkerDto>.Success(dto);
    }

    public async Task<ServiceResult<Guid>> ResolveWorkerUserIdAsync(Guid officeId, Guid profileId, CancellationToken ct = default)
    {
        var profile = await uow.Repository<JobSeekerProfile>().FindAsync(p => p.Id == profileId && p.EnteredByOfficeId == officeId, ct: ct);
        return profile is null
            ? ServiceResult<Guid>.NotFound("العامل ده مش متسجل من مكتبك.")
            : ServiceResult<Guid>.Success(profile.UserId);
    }

    public async Task LogActivityAsync(Guid officeId, Guid profileId, Guid staffUserId, string action, CancellationToken ct = default)
    {
        await uow.Repository<DataEntryActivity>().AddAsync(new DataEntryActivity
        {
            Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = profileId, UserId = staffUserId, Action = action,
        }, ct);
        await uow.SaveChangesAsync(ct);
    }

    public async Task<ServiceResult<PagedResult<JobListItemDto>>> RecommendedJobsAsync(
        Guid officeId, Guid profileId, int pageIndex, int pageSize, CancellationToken ct = default)
    {
        var resolved = await ResolveWorkerUserIdAsync(officeId, profileId, ct);
        if (!resolved.IsSuccess) return ServiceResult<PagedResult<JobListItemDto>>.NotFound(resolved.ErrorMessages.ToArray());

        // Ranked by the worker's own match percent, this office's ads only — the worker is only
        // ever approved at the office that registered them (JobApplicationService's rule).
        return await jobSearchService.SearchAsync(
            new JobSearchQueryDto { OfficeId = officeId, PageIndex = pageIndex, PageSize = pageSize }, resolved.Data, ct);
    }

    public async Task<ServiceResult<List<ApplyForWorkerResultDto>>> ApplyAsync(
        Guid officeId, Guid staffUserId, ApplyForWorkersDto dto, CancellationToken ct = default)
    {
        var ad = await uow.Repository<JobAdvertisement>().FindAsync(a => a.Id == dto.JobAdvertisementId, ct: ct);
        if (ad is null || ad.Status != JobAdvertisementStatus.Published)
            return ServiceResult<List<ApplyForWorkerResultDto>>.NotFound("الإعلان ده مش متاح.");
        if (ad.OfficeId != officeId)
            return ServiceResult<List<ApplyForWorkerResultDto>>.Forbidden("الإعلان ده تبع مكتب تاني — عمال مكتبك متوافق عليهم في مكتبك بس.");

        var workerIds = dto.WorkerIds.Distinct().ToList();
        var profiles = (await uow.Repository<JobSeekerProfile>().ListAsync(p => workerIds.Contains(p.Id) && p.EnteredByOfficeId == officeId, ct: ct))
            .ToDictionary(p => p.Id);
        var blocked = await LoadApplyBlocksAsync(officeId, profiles.Values.ToList(), ad.Id, ct);

        var results = new List<ApplyForWorkerResultDto>();
        foreach (var workerId in workerIds)
        {
            if (!profiles.TryGetValue(workerId, out var profile))
            {
                results.Add(new ApplyForWorkerResultDto { WorkerId = workerId, Status = DataEntryApplyStatuses.NotFound, Message = "العامل ده مش متسجل من مكتبك." });
                continue;
            }
            if (blocked.TryGetValue(profile.Id, out var reason))
            {
                results.Add(new ApplyForWorkerResultDto { WorkerId = workerId, FullName = profile.FullName, Status = reason, Message = BlockMessage(reason) });
                continue;
            }

            var created = await jobApplicationService.CreateAsync(
                profile.UserId, new CreateJobApplicationDto { JobAdvertisementId = ad.Id }, ct, appliedByUserId: staffUserId);
            if (created.IsSuccess)
            {
                await LogActivityAsync(officeId, profile.Id, staffUserId, $"قدّم على وظيفة \"{ad.Title}\"", ct);
                results.Add(new ApplyForWorkerResultDto { WorkerId = workerId, FullName = profile.FullName, Status = DataEntryApplyStatuses.Applied });
            }
            else
            {
                results.Add(new ApplyForWorkerResultDto
                {
                    WorkerId = workerId, FullName = profile.FullName, Status = DataEntryApplyStatuses.Failed,
                    Message = string.Join(" ", created.ErrorMessages),
                });
            }
        }

        return ServiceResult<List<ApplyForWorkerResultDto>>.Success(results);
    }

    private static string BlockMessage(string reason) => reason switch
    {
        DataEntryApplyStatuses.AlreadyApplied => "متقدّم على الإعلان ده قبل كده.",
        DataEntryApplyStatuses.NotApproved => "ملفه لسه مش متوافق عليه من المكتب.",
        DataEntryApplyStatuses.Employed => "متسجل إنه شغال دلوقتي.",
        _ => reason,
    };

    /// <summary>Why each worker can't be applied to the ad (missing = can), mirroring
    /// JobApplicationService.CreateAsync's own checks so the picker can grey them out up front.</summary>
    private async Task<Dictionary<Guid, string>> LoadApplyBlocksAsync(Guid officeId, List<JobSeekerProfile> profiles, Guid adId, CancellationToken ct)
    {
        var ids = profiles.Select(p => p.Id).ToList();
        if (ids.Count == 0) return [];
        var officeApps = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(a => ids.Contains(a.JobSeekerId), ct: ct);
        var applied = (await uow.Repository<JobApplication>().ListAsync(
            a => a.JobAdvertisementId == adId && ids.Contains(a.JobSeekerId) && a.WithdrawnAt == null, ct: ct))
            .Select(a => a.JobSeekerId).ToHashSet();

        var result = new Dictionary<Guid, string>();
        foreach (var id in ids)
        {
            if (applied.Contains(id)) result[id] = DataEntryApplyStatuses.AlreadyApplied;
            else if (officeApps.Any(a => a.JobSeekerId == id && a.EmployedAt != null && a.LeftJobAt == null)) result[id] = DataEntryApplyStatuses.Employed;
            else if (!officeApps.Any(a => a.JobSeekerId == id && a.OfficeId == officeId && a.ReviewStatus == JobSeekerReviewStatus.Approved))
                result[id] = DataEntryApplyStatuses.NotApproved;
        }
        return result;
    }

    private async Task<List<DataEntryWorkerListItemDto>> ToListItemsAsync(
        Guid officeId, IReadOnlyList<JobSeekerProfile> profiles, Guid? jobAdId, CancellationToken ct)
    {
        var ids = profiles.Select(p => p.Id).ToList();
        if (ids.Count == 0) return [];

        var officeApps = await uow.Repository<JobSeekerOfficeApplication>().ListAsync(a => ids.Contains(a.JobSeekerId), ct: ct);
        var activities = await uow.Repository<DataEntryActivity>().ListAsync(a => ids.Contains(a.JobSeekerId), ct: ct);
        var lastByWorker = activities.GroupBy(a => a.JobSeekerId).ToDictionary(g => g.Key, g => g.MaxBy(a => a.At)!);
        var names = await LoadNamesAsync(
            profiles.Where(p => p.EnteredByUserId.HasValue).Select(p => p.EnteredByUserId!.Value)
                .Concat(lastByWorker.Values.Select(a => a.UserId)), ct);
        var blocks = jobAdId.HasValue ? await LoadApplyBlocksAsync(officeId, profiles.ToList(), jobAdId.Value, ct) : null;

        return profiles.Select(p =>
        {
            var last = lastByWorker.GetValueOrDefault(p.Id);
            var app = officeApps.FirstOrDefault(a => a.JobSeekerId == p.Id && a.OfficeId == officeId);
            return new DataEntryWorkerListItemDto
            {
                ProfileId = p.Id,
                UserId = p.UserId,
                FullName = p.FullName,
                NationalId = p.NationalId,
                MobileNumber = p.MobileNumber,
                ReviewStatus = (app?.ReviewStatus ?? JobSeekerReviewStatus.Draft).ToString(),
                IsEmployed = officeApps.Any(a => a.JobSeekerId == p.Id && a.EmployedAt != null && a.LeftJobAt == null),
                EnteredByName = p.EnteredByUserId.HasValue ? names.GetValueOrDefault(p.EnteredByUserId.Value) : null,
                CreatedAt = p.CreationDate,
                LastActivityByName = last is null ? null : names.GetValueOrDefault(last.UserId),
                LastActivityAt = last?.At,
                ApplyBlockedReason = blocks?.GetValueOrDefault(p.Id),
            };
        }).ToList();
    }

    private async Task<Dictionary<Guid, string>> LoadNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        return (await uow.Repository<ApplicationUser>().ListAsync(u => ids.Contains(u.Id), ct: ct)).ToDictionary(u => u.Id, u => u.FullName);
    }

    /// <summary>10 characters without look-alikes (0/O, 1/l/I) — easy to read out to a worker —
    /// that always satisfies Identity's password rules here (8+ characters, an uppercase, a
    /// lowercase, a digit and a symbol: only RequiredLength is changed from the defaults).</summary>
    private static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKMNPQRSTUVWXYZ";
        const string lower = "abcdefghjkmnpqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "@#$";
        static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];

        // Shaped like "Kmrt@4827P": letters, a symbol, digits, a closing capital.
        var chars = new[]
        {
            Pick(upper), Pick(lower), Pick(lower), Pick(lower), Pick(symbols),
            Pick(digits), Pick(digits), Pick(digits), Pick(digits), Pick(upper),
        };
        return new string(chars);
    }
}

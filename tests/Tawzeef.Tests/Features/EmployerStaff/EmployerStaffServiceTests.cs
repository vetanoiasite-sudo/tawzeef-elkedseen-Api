using Microsoft.Extensions.Configuration;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.EmployerStaff;
using Tawzeef.Application.Features.Notifications;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.Employers;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Authorization;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.EmployerStaff;

/// <summary>Confirmed 2026-12-08: an employer invites up to 5 staff once an office approved the
/// company; staff work for the company but never see its profile/documents or manage staff; the
/// company's notifications reach them too (except news about the company's own profile).</summary>
public class EmployerStaffServiceTests
{
    private sealed class FakeJwt : IJwtTokenGenerator
    {
        public (string AccessToken, DateTime ExpiresAt) GenerateToken(Guid userId, string fullName, bool isSuperAdmin, Guid? officeId, string? securityStamp) =>
            ("token", DateTime.UtcNow.AddHours(8));
    }

    private sealed class Caller(Guid id) : ICurrentUser
    {
        public Guid? Id => id;
        public string? FullName => null;
        public bool IsSuperAdmin => false;
        public Guid? OfficeId => null;
    }

    private sealed record Setup(AppDbContext Context, EmployerStaffService Service, RecordingEmailSender Email, Employer Employer, EmployerOfficeApplication OfficeApp);

    private static async Task<Setup> ArrangeAsync(bool approved = true)
    {
        var context = InMemoryDbContextFactory.Create();
        var owner = TestIdentity.AddUser(context, "صاحب الشركة", "owner@example.com");
        var employer = new Employer { Id = Guid.NewGuid(), UserId = owner.Id, LegalName = "شركة", DisplayName = "شركة النور" };
        var app = new EmployerOfficeApplication
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, OfficeId = Guid.NewGuid(),
            VerificationStatus = approved ? EmployerVerificationStatus.Approved : EmployerVerificationStatus.Submitted,
        };
        context.Employers.Add(employer);
        context.EmployerOfficeApplications.Add(app);
        await context.SaveChangesAsync();
        var email = new RecordingEmailSender();
        var service = new EmployerStaffService(new UnitOfWork(context), TestIdentity.UserManager(context), email, new ConfigurationBuilder().Build(), new FakeJwt());
        return new Setup(context, service, email, employer, app);
    }

    private static Task<ServiceResult> Invite(Setup s, string email) =>
        s.Service.InviteAsync(s.Employer.UserId, new InviteEmployerStaffDto { FullName = "موظف " + email[..3], Email = email }, "http://localhost");

    private static async Task<Guid> InviteAndAccept(Setup s, string email)
    {
        Assert.True((await Invite(s, email)).IsSuccess);
        var token = s.Context.EmployerStaffInvites.Single(i => i.Email == email).InviteToken;
        var accepted = await s.Service.AcceptInviteAsync(new AcceptEmployerInviteDto { InviteToken = token, Password = "Staff@1234" });
        Assert.True(accepted.IsSuccess);
        Assert.Equal(("Employer", false, s.Employer.Id), (accepted.Data!.Role, accepted.Data.IsEmployerOwner, accepted.Data.EmployerId!.Value));
        return accepted.Data.UserId;
    }

    [Fact]
    public async Task Invite_NeedsOfficeApproval()
    {
        var s = await ArrangeAsync(approved: false);
        Assert.Equal(ResultError.Validation, (await Invite(s, "a@example.com")).Error);

        s.OfficeApp.VerificationStatus = EmployerVerificationStatus.Approved;
        s.OfficeApp.CooperationStatus = EmployerCooperationStatus.Stopped;
        await s.Context.SaveChangesAsync();
        Assert.Equal(ResultError.Validation, (await Invite(s, "a@example.com")).Error);
    }

    [Fact]
    public async Task AtMostFiveStaff_CountingPendingInvites_AndStoppingFreesASeat()
    {
        var s = await ArrangeAsync();
        var first = await InviteAndAccept(s, "s1@example.com");
        foreach (var e in new[] { "s2@example.com", "s3@example.com", "s4@example.com", "s5@example.com" })
            Assert.True((await Invite(s, e)).IsSuccess);

        Assert.Equal(ResultError.Validation, (await Invite(s, "s6@example.com")).Error);

        var member = s.Context.EmployerMembers.Single(m => m.UserId == first);
        Assert.True((await s.Service.RemoveAsync(s.Employer.UserId, member.Id)).IsSuccess);
        Assert.Equal(EmployerMemberStatus.Revoked, s.Context.EmployerMembers.Single().Status);
        Assert.Equal(AccountStatus.Deactivated, s.Context.Users.Single(u => u.Id == first).AccountStatus);
        Assert.True((await Invite(s, "s6@example.com")).IsSuccess);
    }

    [Fact]
    public async Task CancelledInvite_SaysItWasCancelled()
    {
        var s = await ArrangeAsync();
        Assert.True((await Invite(s, "c1@example.com")).IsSuccess);
        var invite = s.Context.EmployerStaffInvites.Single(i => i.Email == "c1@example.com");
        Assert.True((await s.Service.RemoveAsync(s.Employer.UserId, invite.Id)).IsSuccess);

        var accepted = await s.Service.AcceptInviteAsync(new AcceptEmployerInviteDto { InviteToken = invite.InviteToken, Password = "Staff@1234" });

        Assert.Equal(ResultError.Validation, accepted.Error);
        Assert.Contains("لغى الدعوة", accepted.ErrorMessages.Single());
    }

    [Fact]
    public async Task Invite_RejectsRegisteredEmail_AndOnlyTheOwnerManagesStaff()
    {
        var s = await ArrangeAsync();
        Assert.Equal(ResultError.Conflict, (await Invite(s, "owner@example.com")).Error);

        var staffUserId = await InviteAndAccept(s, "s1@example.com");
        var byStaff = await s.Service.InviteAsync(staffUserId, new InviteEmployerStaffDto { FullName = "x", Email = "x@example.com" }, null);
        Assert.Equal(ResultError.Forbidden, byStaff.Error);
        Assert.Equal(ResultError.Forbidden, (await s.Service.ListAsync(staffUserId)).Error);
    }

    [Fact]
    public async Task Staff_ResolveToTheCompany_ButHoldNoOwnerPermissions()
    {
        var s = await ArrangeAsync();
        var staffUserId = await InviteAndAccept(s, "s1@example.com");

        Assert.Equal(s.Employer.Id, (await EmployerAccounts.FindForUserAsync(new UnitOfWork(s.Context), staffUserId))!.Id);

        var checker = new PermissionChecker(s.Context);
        var staff = new Caller(staffUserId);
        foreach (var allowed in new[] { "jobadvertisements.create", "jobapplications.updateoutcome", "interviews.schedule", "employers.viewoffices", "complaints.create" })
            Assert.True(await checker.HasPermissionAsync(staff, allowed), allowed);
        foreach (var denied in new[] { "employers.viewown", "employers.editown", "employers.uploaddocuments", "employers.submit", "employers.managestaff" })
            Assert.False(await checker.HasPermissionAsync(staff, denied), denied);
        Assert.True(await checker.HasPermissionAsync(new Caller(s.Employer.UserId), "employers.managestaff"));

        var member = s.Context.EmployerMembers.Single();
        await s.Service.RemoveAsync(s.Employer.UserId, member.Id);
        Assert.False(await checker.HasPermissionAsync(staff, "jobadvertisements.create"));
    }

    [Fact]
    public async Task CompanyNotifications_ReachStaff_ExceptCompanyProfileNews()
    {
        var s = await ArrangeAsync();
        var staffUserId = await InviteAndAccept(s, "s1@example.com");
        var notifications = new NotificationService(new UnitOfWork(s.Context), TestIdentity.UserManager(s.Context), s.Email);

        await notifications.CreateAsync(null, s.Employer.UserId, "JobApplication.Submitted", "متقدم جديد");
        await notifications.CreateAsync(null, s.Employer.UserId, "EmployerDocument.Rejected", "مستند مرفوض");
        await s.Context.SaveChangesAsync();

        var staffRows = s.Context.Notifications.Where(n => n.RecipientUserId == staffUserId).Select(n => n.EventType).ToList();
        Assert.Equal(["JobApplication.Submitted"], staffRows);
        Assert.Equal(2, s.Context.Notifications.Count(n => n.RecipientUserId == s.Employer.UserId));
    }

    [Fact]
    public async Task Activity_IsLoggedWithWho()
    {
        var s = await ArrangeAsync();
        var staffUserId = await InviteAndAccept(s, "s1@example.com");

        await s.Service.LogAdAsync(staffUserId, Guid.NewGuid(), "محاسب", "أنشأ إعلان");
        await s.Service.LogAdAsync(Guid.NewGuid(), Guid.NewGuid(), "x", "أنشأ إعلان"); // not a company account: ignored

        var activity = (await s.Service.ActivityAsync(s.Employer.UserId, 50)).Data!;
        Assert.Contains(activity, a => a.Action == "أنشأ إعلان \"محاسب\"" && a.ByName == "موظف s1@" && !a.ByOwner);
        Assert.DoesNotContain(activity, a => a.Action.Contains("\"x\""));
    }
}

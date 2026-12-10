using ClosedXML.Excel;
using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;
using Tawzeef.Application.Features.Exports;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.JobApplications;
using Tawzeef.Domain.Entities.JobSeekers;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Enums;
using Tawzeef.Infrastructure.Excel;
using Tawzeef.Infrastructure.Persistence;
using Tawzeef.Tests.TestHelpers;

namespace Tawzeef.Tests.Features.Exports;

/// <summary>2026-12-10: the office's Excel downloads.</summary>
public class OfficeExportTests
{
    [Fact]
    public void Workbook_IsRightToLeft_AndKeepsIdsAsText()
    {
        var bytes = new ClosedXmlExcelBuilder().Build([
            new ExcelSheet("الباحثين", ["الاسم", "الرقم القومي", "تاريخ التسجيل", "السن"],
                [["باحث", "29001011234567", new DateTime(2026, 12, 10, 14, 30, 0), 30]]),
        ]);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var ws = workbook.Worksheet(1);
        Assert.True(ws.RightToLeft);
        Assert.Equal("الرقم القومي", ws.Cell(1, 2).GetString());
        Assert.Equal(XLDataType.Text, ws.Cell(2, 2).DataType);
        Assert.Equal("29001011234567", ws.Cell(2, 2).GetString());
        Assert.Equal(XLDataType.DateTime, ws.Cell(2, 3).DataType);
        Assert.Equal(30, ws.Cell(2, 4).GetValue<int>());
    }

    [Fact]
    public async Task Report_CountsThePeriod_AndTheDownloadIsOnRecord()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var officeId = Guid.NewGuid();
        var otherOffice = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var inside = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        var outside = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

        await uow.Repository<JobSeekerOfficeApplication>().AddRangeAsync([
            new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = Guid.NewGuid(), CreationDate = inside, ApprovedAt = inside, ReviewStatus = JobSeekerReviewStatus.Approved },
            new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobSeekerId = Guid.NewGuid(), CreationDate = outside },
            new JobSeekerOfficeApplication { Id = Guid.NewGuid(), OfficeId = otherOffice, JobSeekerId = Guid.NewGuid(), CreationDate = inside },
        ]);
        var ad = new JobAdvertisement { Id = Guid.NewGuid(), OfficeId = officeId, EmployerId = Guid.NewGuid(), Title = "محاسب", PublishedAt = inside, VacancyCount = 3, Status = JobAdvertisementStatus.Published };
        await uow.Repository<JobAdvertisement>().AddAsync(ad);
        await uow.Repository<JobApplication>().AddRangeAsync([
            new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = Guid.NewGuid(), AppliedAt = inside, HiredAt = inside },
            new JobApplication { Id = Guid.NewGuid(), OfficeId = officeId, JobAdvertisementId = ad.Id, JobSeekerId = Guid.NewGuid(), AppliedAt = inside },
        ]);
        await uow.SaveChangesAsync();

        var service = new OfficeExportService(uow, new ClosedXmlExcelBuilder(), null!, null!, null!, new AccountsService(uow, new FakeFileStorage()));
        var result = await service.ReportAsync(officeId, userId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        Assert.True(result.IsSuccess);
        Assert.EndsWith(".xlsx", result.Data!.FileName);
        using var workbook = new XLWorkbook(new MemoryStream(result.Data.Content));
        var summary = workbook.Worksheet("ملخص");
        int Value(string label) => summary.RowsUsed().First(r => r.Cell(1).GetString() == label).Cell(2).GetValue<int>();
        Assert.Equal(1, Value("طالبي عمل سجّلوا"));
        Assert.Equal(1, Value("طالبي عمل اتوافق عليهم"));
        Assert.Equal(1, Value("إعلانات وظايف اتنشرت"));
        Assert.Equal(3, Value("عدد الشواغر في الإعلانات اللي اتنشرت"));
        Assert.Equal(2, Value("تقديمات على الوظايف"));
        Assert.Equal(1, Value("تعيينات"));

        var record = Assert.Single(await uow.Repository<OfficeDecision>().ListAsync());
        Assert.Equal((OfficeDecisionTargetType.ExcelFile, OfficeDecisionType.Downloaded, userId, officeId),
            (record.TargetType, record.DecisionType, record.DecidedBy, record.OfficeId));
    }

    [Fact]
    public async Task Report_RefusesAnEndBeforeTheStart()
    {
        await using var context = InMemoryDbContextFactory.Create();
        var uow = new UnitOfWork(context);
        var service = new OfficeExportService(uow, new ClosedXmlExcelBuilder(), null!, null!, null!, new AccountsService(uow, new FakeFileStorage()));
        var result = await service.ReportAsync(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1));
        Assert.False(result.IsSuccess);
    }
}

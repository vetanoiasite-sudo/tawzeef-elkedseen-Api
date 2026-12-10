using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tawzeef.Domain.Entities.Courses;

namespace Tawzeef.Infrastructure.Persistence.Configurations;

/// <summary>El-Kedseen 2026-12-10: the office's public courses (OfficeCourse's doc comment).</summary>
public class OfficeCourseConfiguration : IEntityTypeConfiguration<OfficeCourse>
{
    public void Configure(EntityTypeBuilder<OfficeCourse> b)
    {
        b.ToTable("OfficeCourses");
        b.HasKey(x => x.Id);

        b.Property(x => x.Title).IsRequired().HasMaxLength(200);
        b.Property(x => x.Summary).HasMaxLength(500);
        b.Property(x => x.Description).HasMaxLength(4000);
        b.Property(x => x.WhatYouLearn).HasMaxLength(3000);
        b.Property(x => x.TargetAudience).HasMaxLength(1000);
        b.Property(x => x.Requirements).HasMaxLength(1000);
        b.Property(x => x.InstructorName).HasMaxLength(200);
        b.Property(x => x.InstructorBio).HasMaxLength(1000);
        b.Property(x => x.Location).HasMaxLength(300);
        b.Property(x => x.ScheduleText).HasMaxLength(300);
        b.Property(x => x.DurationText).HasMaxLength(200);
        b.Property(x => x.Price).HasColumnType("decimal(18,2)");
        b.Property(x => x.PriceNote).HasMaxLength(300);
        b.Property(x => x.ContactPhone).HasMaxLength(30);
        b.Property(x => x.RegistrationUrl).HasMaxLength(1000);

        b.HasMany(x => x.Images).WithOne().HasForeignKey(i => i.CourseId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.OfficeId, x.Status });
    }
}

public class OfficeCourseImageConfiguration : IEntityTypeConfiguration<OfficeCourseImage>
{
    public void Configure(EntityTypeBuilder<OfficeCourseImage> b)
    {
        b.ToTable("OfficeCourseImages");
        b.HasKey(x => x.Id);
        b.Property(x => x.StorageKey).IsRequired().HasMaxLength(500);
        b.Property(x => x.OriginalFileName).IsRequired().HasMaxLength(260);
        b.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
        b.HasIndex(x => new { x.CourseId, x.SortOrder });
    }
}

/// <summary>El-Kedseen 2026-12-10: money recorded for a course by محاسب الكورسات.</summary>
public class OfficeCoursePaymentConfiguration : IEntityTypeConfiguration<OfficeCoursePayment>
{
    public void Configure(EntityTypeBuilder<OfficeCoursePayment> b)
    {
        b.ToTable("OfficeCoursePayments");
        b.HasKey(x => x.Id);
        b.Property(x => x.PayerName).IsRequired().HasMaxLength(200);
        b.Property(x => x.PayerPhone).HasMaxLength(30);
        b.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        b.Property(x => x.Currency).IsRequired().HasMaxLength(10);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.ReceiptStorageKey).HasMaxLength(500);
        b.Property(x => x.ReceiptOriginalFileName).HasMaxLength(260);
        b.Property(x => x.ReceiptContentType).HasMaxLength(100);
        b.HasIndex(x => new { x.OfficeId, x.PaidAt });
        b.HasIndex(x => x.CourseId);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tawzeef.Domain.Entities.JobAdvertisements;

namespace Tawzeef.Infrastructure.Persistence.Configurations;

public class JobAdvertisementCvTopUpConfiguration : IEntityTypeConfiguration<JobAdvertisementCvTopUp>
{
    public void Configure(EntityTypeBuilder<JobAdvertisementCvTopUp> b)
    {
        b.ToTable("JobAdvertisementCvTopUps");
        b.HasKey(x => x.Id);

        b.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        b.Property(x => x.Currency).IsRequired().HasMaxLength(3);
        b.Property(x => x.ToPackageName).HasMaxLength(100);
        b.Property(x => x.ReceiptOriginalFileName).HasMaxLength(260);
        b.Property(x => x.ReceiptContentType).HasMaxLength(100);
        b.Property(x => x.RejectionReason).HasMaxLength(500);

        b.HasIndex(x => new { x.JobAdvertisementId, x.Status });
        b.HasIndex(x => new { x.OfficeId, x.Status, x.PaidAt });
    }
}

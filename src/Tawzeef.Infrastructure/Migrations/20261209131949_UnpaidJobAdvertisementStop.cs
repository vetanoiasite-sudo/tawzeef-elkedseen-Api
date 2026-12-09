using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tawzeef.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnpaidJobAdvertisementStop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PaymentDueAt",
                table: "JobAdvertisements",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaymentDueReminderSentAt",
                table: "JobAdvertisements",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StoppedForNonPaymentAt",
                table: "JobAdvertisements",
                type: "datetime2",
                nullable: true);

            // 2026-12-09: ads already live and unpaid get the same 3 days, counted from this
            // deployment — none of them stops the moment the rule ships.
            migrationBuilder.Sql(@"
UPDATE a SET PaymentDueAt = DATEADD(day, 3, SYSUTCDATETIME())
FROM JobAdvertisements a
WHERE a.Status IN (7, 8) AND a.PublishedAt IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM AdvertisementPayments p WHERE p.JobAdvertisementId = a.Id AND p.PaymentStatus = 1);"); // 1 = Paid
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaymentDueAt",
                table: "JobAdvertisements");

            migrationBuilder.DropColumn(
                name: "PaymentDueReminderSentAt",
                table: "JobAdvertisements");

            migrationBuilder.DropColumn(
                name: "StoppedForNonPaymentAt",
                table: "JobAdvertisements");
        }
    }
}

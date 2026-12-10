using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tawzeef.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OfficeWorkingHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // El-Kedseen 2026-12-10 (product owner): existing offices start with 8 AM–11 PM, Egypt
            // time (EmploymentOffice.WorkingHoursStart/End) — the service manager changes them later.
            migrationBuilder.AddColumn<int>(
                name: "WorkingHoursEnd",
                table: "EmploymentOffices",
                type: "int",
                nullable: false,
                defaultValue: 23);

            migrationBuilder.AddColumn<int>(
                name: "WorkingHoursStart",
                table: "EmploymentOffices",
                type: "int",
                nullable: false,
                defaultValue: 8);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WorkingHoursEnd",
                table: "EmploymentOffices");

            migrationBuilder.DropColumn(
                name: "WorkingHoursStart",
                table: "EmploymentOffices");
        }
    }
}

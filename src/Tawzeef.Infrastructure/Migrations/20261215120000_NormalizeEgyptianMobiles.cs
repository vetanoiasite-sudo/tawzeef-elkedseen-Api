using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tawzeef.Infrastructure.Persistence;

#nullable disable

namespace Tawzeef.Infrastructure.Migrations
{
    /// <summary>Confirmed 2026-12-15 (UX review, product owner): every stored personal mobile gets
    /// the one form "01XXXXXXXXX" (Application.Common.EgyptianMobile). Numbers that are a valid
    /// Egyptian mobile written as "+201…", "201…" or "00201…" are rewritten; anything else (a wrong
    /// number of digits, a foreign number) is left exactly as it is — its owner is asked for a valid
    /// one the next time they edit. Data only, no schema change, so no model snapshot change.
    /// A user whose normalized number already belongs to another account keeps the old value (the
    /// unique PhoneNumber/UserName indexes), so this can never fail half-way.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261215120000_NormalizeEgyptianMobiles")]
    public partial class NormalizeEgyptianMobiles : Migration
    {
        // '0' + the last 10 digits when the value is a valid Egyptian mobile in an international form.
        private static string Canonical(string column) => $@"CASE
    WHEN {column} LIKE '+201[0125][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]' THEN '0' + RIGHT({column}, 10)
    WHEN {column} LIKE '00201[0125][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]' THEN '0' + RIGHT({column}, 10)
    WHEN {column} LIKE '201[0125][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]' THEN '0' + RIGHT({column}, 10)
    ELSE NULL END";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Accounts whose user name IS their mobile (job seekers, employers, advertisers,
            // data-entry workers). Staff accounts use their email as user name and are untouched.
            migrationBuilder.Sql($@"
WITH c AS (
    SELECT Id, {Canonical("PhoneNumber")} AS NewPhone
    FROM AspNetUsers
    WHERE PhoneNumber IS NOT NULL AND UserName = PhoneNumber
), ranked AS (
    SELECT c.Id, c.NewPhone, ROW_NUMBER() OVER (PARTITION BY c.NewPhone ORDER BY c.Id) AS rn
    FROM c WHERE c.NewPhone IS NOT NULL
)
UPDATE u SET u.PhoneNumber = r.NewPhone, u.UserName = r.NewPhone, u.NormalizedUserName = UPPER(r.NewPhone)
FROM AspNetUsers u JOIN ranked r ON r.Id = u.Id
WHERE r.rn = 1
  AND NOT EXISTS (SELECT 1 FROM AspNetUsers o WHERE o.Id <> u.Id
                  AND (o.PhoneNumber = r.NewPhone OR o.NormalizedUserName = UPPER(r.NewPhone)));");

            migrationBuilder.Sql($@"
UPDATE JobSeekerProfiles SET MobileNumber = {Canonical("MobileNumber")}
WHERE {Canonical("MobileNumber")} IS NOT NULL;");

            migrationBuilder.Sql($@"
UPDATE Employers SET HiringContactPhone = {Canonical("HiringContactPhone")}
WHERE {Canonical("HiringContactPhone")} IS NOT NULL;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data normalization only — the original spelling of each number is not kept.
        }
    }
}

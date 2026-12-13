using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhysioLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClinicProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClinicProfiles",
                columns: table => new
                {
                    ClinicProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(201)", maxLength: 201, nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TherapistId = table.Column<Guid>(type: "uuid", nullable: true),
                    SecretHash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    MustChangeSecret = table.Column<bool>(type: "boolean", nullable: false),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SecretVersion = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastUnlockedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicProfiles", x => x.ClinicProfileId);
                    table.CheckConstraint("CK_ClinicProfiles_Role_TherapistId", "(\"Role\" = 'Therapist') = (\"TherapistId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ClinicProfiles_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicProfiles_Therapists_TherapistId",
                        column: x => x.TherapistId,
                        principalTable: "Therapists",
                        principalColumn: "TherapistId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicProfiles_ClinicId_Role",
                table: "ClinicProfiles",
                columns: new[] { "ClinicId", "Role" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicProfiles_TherapistId",
                table: "ClinicProfiles",
                column: "TherapistId",
                unique: true,
                filter: "\"TherapistId\" IS NOT NULL");

            // Every therapist who hasn't left gets a profile, including those on leave
            // (IsActive = false). It has no PIN until the owner sets one.
            migrationBuilder.Sql("""
                INSERT INTO "ClinicProfiles" (
                    "ClinicProfileId", "ClinicId", "DisplayName", "Role", "TherapistId",
                    "SecretHash", "MustChangeSecret", "FailedAttempts", "LockedUntilUtc",
                    "SecretVersion", "IsActive", "LastUnlockedAtUtc",
                    "CreatedAt", "UpdatedAt", "IsDeleted")
                SELECT gen_random_uuid(), "ClinicId", btrim(btrim("FirstName") || ' ' || btrim("LastName")), 'Therapist', "TherapistId",
                       NULL, false, 0, NULL,
                       1, true, NULL,
                       now(), now(), false
                FROM "Therapists"
                WHERE "IsDeleted" = false;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClinicProfiles");
        }
    }
}

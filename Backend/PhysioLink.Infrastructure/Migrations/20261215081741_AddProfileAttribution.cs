using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhysioLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByProfileId",
                table: "ExerciseAssignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedByProfileId",
                table: "ExerciseAssignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByProfileId",
                table: "ClinicalNotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedByProfileId",
                table: "ClinicalNotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DecidedAtUtc",
                table: "Appointments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DecidedByProfileId",
                table: "Appointments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PatientAssignmentHistory",
                columns: table => new
                {
                    PatientAssignmentHistoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromTherapistId = table.Column<Guid>(type: "uuid", nullable: true),
                    FromTherapistName = table.Column<string>(type: "character varying(201)", maxLength: 201, nullable: true),
                    ToTherapistId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToTherapistName = table.Column<string>(type: "character varying(201)", maxLength: 201, nullable: true),
                    ReassignedByProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReassignedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientAssignmentHistory", x => x.PatientAssignmentHistoryId);
                    table.ForeignKey(
                        name: "FK_PatientAssignmentHistory_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PatientAssignmentHistory_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PatientAssignmentHistory_ClinicId",
                table: "PatientAssignmentHistory",
                column: "ClinicId");

            migrationBuilder.CreateIndex(
                name: "IX_PatientAssignmentHistory_PatientId_ReassignedAtUtc",
                table: "PatientAssignmentHistory",
                columns: new[] { "PatientId", "ReassignedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PatientAssignmentHistory");

            migrationBuilder.DropColumn(
                name: "CreatedByProfileId",
                table: "ExerciseAssignments");

            migrationBuilder.DropColumn(
                name: "UpdatedByProfileId",
                table: "ExerciseAssignments");

            migrationBuilder.DropColumn(
                name: "CreatedByProfileId",
                table: "ClinicalNotes");

            migrationBuilder.DropColumn(
                name: "UpdatedByProfileId",
                table: "ClinicalNotes");

            migrationBuilder.DropColumn(
                name: "DecidedAtUtc",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "DecidedByProfileId",
                table: "Appointments");
        }
    }
}

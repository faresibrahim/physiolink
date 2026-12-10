using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhysioLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClinicalNoteTherapistNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SignedByTherapistName",
                table: "ClinicalNotes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TherapistName",
                table: "ClinicalNotes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TherapistName",
                table: "ClinicalNoteAddenda",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SignedByTherapistName",
                table: "ClinicalNotes");

            migrationBuilder.DropColumn(
                name: "TherapistName",
                table: "ClinicalNotes");

            migrationBuilder.DropColumn(
                name: "TherapistName",
                table: "ClinicalNoteAddenda");
        }
    }
}

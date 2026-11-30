using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhysioLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExerciseCompletions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExerciseCompletions",
                columns: table => new
                {
                    ExerciseCompletionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExerciseAssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<Guid>(type: "uuid", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Rating = table.Column<int>(type: "integer", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExerciseCompletions", x => x.ExerciseCompletionId);
                    table.ForeignKey(
                        name: "FK_ExerciseCompletions_ExerciseAssignments_ExerciseAssignmentId",
                        column: x => x.ExerciseAssignmentId,
                        principalTable: "ExerciseAssignments",
                        principalColumn: "ExerciseAssignmentId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseCompletions_ExerciseAssignmentId_Day",
                table: "ExerciseCompletions",
                columns: new[] { "ExerciseAssignmentId", "Day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseCompletions_PatientId_Day",
                table: "ExerciseCompletions",
                columns: new[] { "PatientId", "Day" });

            // Seed history from the one log each assignment already holds (its
            // latest), on the clinic-local day it happened. Soft-deleted
            // assignments are included: their history still counts.
            migrationBuilder.Sql("""
                INSERT INTO "ExerciseCompletions"
                    ("ExerciseCompletionId", "ExerciseAssignmentId", "PatientId", "Day", "Rating", "CompletedAt")
                SELECT gen_random_uuid(), "ExerciseAssignmentId", "PatientId",
                       ("CompletedAt" AT TIME ZONE 'Asia/Hebron')::date, "Feedback", "CompletedAt"
                FROM "ExerciseAssignments"
                WHERE "CompletedAt" IS NOT NULL AND "Feedback" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExerciseCompletions");
        }
    }
}

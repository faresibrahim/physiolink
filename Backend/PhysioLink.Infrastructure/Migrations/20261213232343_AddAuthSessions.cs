using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhysioLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthSessions",
                columns: table => new
                {
                    AuthSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClinicProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    SecretVersion = table.Column<int>(type: "integer", nullable: true),
                    KeepSignedIn = table.Column<bool>(type: "boolean", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PreviousTokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RotatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthSessions", x => x.AuthSessionId);
                    table.ForeignKey(
                        name: "FK_AuthSessions_ClinicProfiles_ClinicProfileId",
                        column: x => x.ClinicProfileId,
                        principalTable: "ClinicProfiles",
                        principalColumn: "ClinicProfileId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AuthSessions_Users_ApplicationUserId",
                        column: x => x.ApplicationUserId,
                        principalTable: "Users",
                        principalColumn: "ApplicationUserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_ApplicationUserId",
                table: "AuthSessions",
                column: "ApplicationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_ClinicProfileId",
                table: "AuthSessions",
                column: "ClinicProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_PreviousTokenHash",
                table: "AuthSessions",
                column: "PreviousTokenHash");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_TokenHash",
                table: "AuthSessions",
                column: "TokenHash",
                unique: true);

            // Clinic logins now use the table above, so these are leftover credentials,
            // stored unhashed. Clinics sign in once more; patients keep their sessions.
            migrationBuilder.Sql("""
                UPDATE "Users" SET "RefreshToken" = NULL, "RefreshTokenExpiry" = NULL
                WHERE "Role" = 'ClinicAdmin';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthSessions");
        }
    }
}

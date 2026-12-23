using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUnconfirmedAttendeeCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "PendingAttendeeConfirmationEmails",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Older versions did not enforce the token relationship.
            migrationBuilder.Sql("""
                DELETE email
                FROM PendingAttendeeConfirmationEmails AS email
                WHERE NOT EXISTS (
                    SELECT 1 FROM VerificationTokens AS token WHERE token.Id = email.Id
                );
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_PendingAttendeeConfirmationEmails_VerificationTokens_Id",
                table: "PendingAttendeeConfirmationEmails",
                column: "Id",
                principalTable: "VerificationTokens",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PendingAttendeeConfirmationEmails_VerificationTokens_Id",
                table: "PendingAttendeeConfirmationEmails");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "PendingAttendeeConfirmationEmails");
        }
    }
}

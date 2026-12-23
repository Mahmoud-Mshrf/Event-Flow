using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendeeConfirmationEmailOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PendingAttendeeConfirmationEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Recipient = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AvailableAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingAttendeeConfirmationEmails", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PendingAttendeeConfirmationEmails_AvailableAtUtc",
                table: "PendingAttendeeConfirmationEmails",
                column: "AvailableAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_PendingAttendeeConfirmationEmails_ExpiresAtUtc",
                table: "PendingAttendeeConfirmationEmails",
                column: "ExpiresAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PendingAttendeeConfirmationEmails");
        }
    }
}

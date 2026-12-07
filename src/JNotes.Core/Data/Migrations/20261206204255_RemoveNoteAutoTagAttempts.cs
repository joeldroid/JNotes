using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JNotes.Core.Data.Migrations;

/// <inheritdoc />
public partial class RemoveNoteAutoTagAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NoteAutoTagAttempts");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NoteAutoTagAttempts",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                NoteId = table.Column<Guid>(type: "uuid", nullable: false),
                FailureCount = table.Column<int>(type: "integer", nullable: false),
                LastAttemptUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Outcome = table.Column<string>(type: "text", nullable: false),
                RetryAfterUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NoteAutoTagAttempts", x => new { x.UserId, x.NoteId });
                table.ForeignKey(
                    name: "FK_NoteAutoTagAttempts_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }
}

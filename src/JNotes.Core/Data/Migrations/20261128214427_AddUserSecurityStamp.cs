using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JNotes.Core.Data.Migrations;

/// <inheritdoc />
public partial class AddUserSecurityStamp : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SecurityStamp",
            table: "Users",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValueSql: "replace(gen_random_uuid()::text, '-', '')");

        // The default exists only to give each existing row its own stamp; the model has none.
        migrationBuilder.Sql("ALTER TABLE \"Users\" ALTER COLUMN \"SecurityStamp\" DROP DEFAULT;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SecurityStamp",
            table: "Users");
    }
}

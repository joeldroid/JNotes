using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace JNotes.Tests.Users;

public class SecurityStampMigrationTests
{
    [Fact]
    public async Task Upgrading_from_InitialCreate_gives_existing_users_distinct_stamps()
    {
        await using var database = await TestPostgresDatabase.CreateAsync();
        var options = new DbContextOptionsBuilder<JNotesDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var db = new JNotesDbContext(options);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync("20261030215725_InitialCreate");
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Users" ("Id", "Username", "CreatedAt", "Role")
            VALUES ('11111111-1111-1111-1111-111111111111', 'one', now(), 'Member'),
                   ('22222222-2222-2222-2222-222222222222', 'two', now(), 'Member')
            """);

        await migrator.MigrateAsync();

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        var stamps = new List<string>();
        await using (var command = new NpgsqlCommand("""SELECT "SecurityStamp" FROM "Users" """, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                stamps.Add(reader.GetString(0));
            }
        }

        Assert.Equal(2, stamps.Count);
        Assert.All(stamps, s => Assert.Matches(new Regex("^[0-9a-f]{32}$"), s));
        Assert.Equal(2, stamps.Distinct().Count());

        await using var defaultCommand = new NpgsqlCommand(
            """SELECT column_default FROM information_schema.columns WHERE table_name = 'Users' AND column_name = 'SecurityStamp'""",
            connection);
        Assert.Equal(DBNull.Value, await defaultCommand.ExecuteScalarAsync());
    }
}

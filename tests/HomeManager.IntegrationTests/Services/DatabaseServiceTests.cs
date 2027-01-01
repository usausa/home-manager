namespace HomeManager.Services;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public sealed class DatabaseServiceTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public DatabaseServiceTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task AppliesMigrationsInOrderAndRejectsChangedChecksums()
    {
        var directory = Directory.CreateTempSubdirectory();
        var cancel = TestContext.Current.CancellationToken;
        try
        {
            var first = Path.Combine(directory.FullName, "1001_test.sql");
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "1002_test.sql"),
                "ALTER TABLE TestMigration ADD COLUMN Name TEXT;", cancel);
            await File.WriteAllTextAsync(first, "CREATE TABLE TestMigration (Id INTEGER);", cancel);
            var service = factory.Services.GetRequiredService<DatabaseService>();

            await service.MigrateAsync(directory.FullName, cancel);
            await service.MigrateAsync(directory.FullName, cancel);

            var config = factory.Services.GetRequiredService<IConfiguration>();
            await using var connection = new SqliteConnection(config.GetConnectionString("Default"));
            await connection.OpenAsync(cancel);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('TestMigration') WHERE name = 'Name';";
            Assert.Equal(1L, await command.ExecuteScalarAsync(cancel));
            await File.AppendAllTextAsync(first, " SELECT 1;", cancel);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.MigrateAsync(directory.FullName, cancel).AsTask()).ConfigureAwait(true);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task FailedMigrationRollsBackItsSchemaChanges()
    {
        var directory = Directory.CreateTempSubdirectory();
        var cancel = TestContext.Current.CancellationToken;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "2001_test.sql"),
                "CREATE TABLE TestFailedMigration (Id INTEGER); SELECT * FROM TestMissingTable;", cancel);
            var service = factory.Services.GetRequiredService<DatabaseService>();
            await Assert.ThrowsAsync<SqliteException>(() => service.MigrateAsync(directory.FullName, cancel).AsTask()).ConfigureAwait(true);
            var config = factory.Services.GetRequiredService<IConfiguration>();
            await using var connection = new SqliteConnection(config.GetConnectionString("Default"));
            await connection.OpenAsync(cancel);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name = 'TestFailedMigration';";
            Assert.Equal(0L, await command.ExecuteScalarAsync(cancel));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}

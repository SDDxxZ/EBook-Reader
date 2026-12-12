using BookReader.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BookReader.Core.Tests;

public sealed class ReaderDatabaseMigrationTests
{
    [Fact]
    public async Task PreservesDefaultsWhenLoadingSettingsSavedBeforeReadingOptionsWereAdded()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bookreader-settings-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "library.db");
        try
        {
            var database = new ReaderDatabase(databasePath);
            await database.InitializeAsync();

            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString();
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO settings (key, value)
                    VALUES ('reader', '{"Theme":"light","Layout":"pages"}');
                    """;
                await command.ExecuteNonQueryAsync();
            }

            var settings = await database.GetSettingsAsync();

            Assert.True(settings.JustifyText);
            Assert.False(settings.TwoPageSpread);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AddsChapterCountToAnExistingLibrary()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bookreader-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "library.db");
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString();
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE books (
                        id TEXT PRIMARY KEY, file_path TEXT NOT NULL, format INTEGER NOT NULL,
                        title TEXT NOT NULL, author TEXT NOT NULL, cover_data_url TEXT NULL,
                        added_at_utc TEXT NOT NULL
                    );
                    INSERT INTO books VALUES ('legacy', 'book.epub', 0, 'Legacy', 'Author', NULL, '2026-01-01T00:00:00Z');
                    """;
                await command.ExecuteNonQueryAsync();
            }

            var database = new ReaderDatabase(databasePath);
            var book = Assert.Single(await database.GetBooksAsync());

            Assert.Equal("legacy", book.Id);
            Assert.Equal(0, book.Progress);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }
}

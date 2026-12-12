using System.Text.Json;
using BookReader.Core.Models;
using Microsoft.Data.Sqlite;

namespace BookReader.Core.Storage;

public sealed class ReaderDatabase(string databasePath)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private bool _initialized;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            return;
        await _initializeLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
                return;
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory is not null)
                Directory.CreateDirectory(directory);
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA foreign_keys = ON;
                CREATE TABLE IF NOT EXISTS books (
                    id TEXT PRIMARY KEY,
                    file_path TEXT NOT NULL,
                    format INTEGER NOT NULL,
                    title TEXT NOT NULL,
                    author TEXT NOT NULL,
                    cover_data_url TEXT NULL,
                    added_at_utc TEXT NOT NULL,
                    chapter_count INTEGER NOT NULL
                );
                CREATE TABLE IF NOT EXISTS reading_progress (
                    book_id TEXT PRIMARY KEY REFERENCES books(id) ON DELETE CASCADE,
                    chapter_index INTEGER NOT NULL,
                    position REAL NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS bookmarks (
                    id TEXT PRIMARY KEY,
                    book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
                    chapter_index INTEGER NOT NULL,
                    position REAL NOT NULL,
                    excerpt TEXT NULL,
                    created_at_utc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
            await MigrateChapterCountAsync(connection, cancellationToken);
            _initialized = true;
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public async Task<IReadOnlyList<LibraryBook>> GetBooksAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT b.id, b.file_path, b.format, b.title, b.author, b.cover_data_url, b.added_at_utc,
                CASE WHEN b.chapter_count > 0
                    THEN (COALESCE(p.chapter_index, 0) + COALESCE(p.position, 0)) * 100.0 / b.chapter_count
                    ELSE 0 END
            FROM books b LEFT JOIN reading_progress p ON p.book_id = b.id
            ORDER BY b.title COLLATE NOCASE;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var books = new List<LibraryBook>();
        while (await reader.ReadAsync(cancellationToken))
        {
            books.Add(new LibraryBook(reader.GetString(0), reader.GetString(1), (BookFormat)reader.GetInt32(2),
                reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Math.Clamp(reader.GetDouble(7), 0, 100)));
        }
        return books;
    }

    public async Task AddBookAsync(Book book, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO books (id, file_path, format, title, author, cover_data_url, added_at_utc, chapter_count)
            VALUES ($id, $path, $format, $title, $author, $cover, $added, $chapterCount)
            ON CONFLICT(id) DO UPDATE SET file_path=excluded.file_path, format=excluded.format,
                title=excluded.title, author=excluded.author, cover_data_url=excluded.cover_data_url,
                chapter_count=excluded.chapter_count;
            """;
        command.Parameters.AddWithValue("$id", book.Id);
        command.Parameters.AddWithValue("$path", book.FilePath);
        command.Parameters.AddWithValue("$format", (int)book.Format);
        command.Parameters.AddWithValue("$title", book.Title);
        command.Parameters.AddWithValue("$author", book.Author);
        command.Parameters.AddWithValue("$cover", (object?)book.CoverDataUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$added", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$chapterCount", book.Chapters.Count);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RemoveBookAsync(string bookId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM books WHERE id = $id;";
        command.Parameters.AddWithValue("$id", bookId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ReadingProgress?> GetProgressAsync(string bookId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT chapter_index, position, updated_at_utc FROM reading_progress WHERE book_id = $id;";
        command.Parameters.AddWithValue("$id", bookId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new ReadingProgress(bookId, reader.GetInt32(0), reader.GetDouble(1),
                DateTime.Parse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind))
            : null;
    }

    public async Task SaveProgressAsync(string bookId, int chapterIndex, double position, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO reading_progress (book_id, chapter_index, position, updated_at_utc)
            VALUES ($id, $chapter, $position, $updated)
            ON CONFLICT(book_id) DO UPDATE SET chapter_index=excluded.chapter_index,
                position=excluded.position, updated_at_utc=excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$id", bookId);
        command.Parameters.AddWithValue("$chapter", chapterIndex);
        command.Parameters.AddWithValue("$position", Math.Clamp(position, 0, 1));
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Bookmark>> GetBookmarksAsync(string bookId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, chapter_index, position, excerpt, created_at_utc
            FROM bookmarks WHERE book_id = $bookId ORDER BY created_at_utc DESC;
            """;
        command.Parameters.AddWithValue("$bookId", bookId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var bookmarks = new List<Bookmark>();
        while (await reader.ReadAsync(cancellationToken))
        {
            bookmarks.Add(new Bookmark(reader.GetString(0), bookId, reader.GetInt32(1), reader.GetDouble(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind)));
        }
        return bookmarks;
    }

    public async Task AddBookmarkAsync(Bookmark bookmark, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO bookmarks (id, book_id, chapter_index, position, excerpt, created_at_utc)
            VALUES ($id, $bookId, $chapter, $position, $excerpt, $created);
            """;
        command.Parameters.AddWithValue("$id", bookmark.Id);
        command.Parameters.AddWithValue("$bookId", bookmark.BookId);
        command.Parameters.AddWithValue("$chapter", bookmark.ChapterIndex);
        command.Parameters.AddWithValue("$position", Math.Clamp(bookmark.Position, 0, 1));
        command.Parameters.AddWithValue("$excerpt", (object?)bookmark.Excerpt ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", bookmark.CreatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RemoveBookmarkAsync(string bookmarkId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM bookmarks WHERE id = $id;";
        command.Parameters.AddWithValue("$id", bookmarkId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ReaderSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE key = 'reader';";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is string json ? JsonSerializer.Deserialize<ReaderSettings>(json) ?? new ReaderSettings() : new ReaderSettings();
    }

    public async Task SaveSettingsAsync(ReaderSettings settings, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ('reader', $value)
            ON CONFLICT(key) DO UPDATE SET value=excluded.value;
            """;
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(settings));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (!_initialized)
            await InitializeAsync(cancellationToken);
    }

    private static async Task MigrateChapterCountAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(books);";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var hasChapterCount = false;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.GetString(1) == "chapter_count")
            {
                hasChapterCount = true;
                break;
            }
        }
        await reader.DisposeAsync();
        if (hasChapterCount)
            return;

        await using var migration = connection.CreateCommand();
        migration.CommandText = "ALTER TABLE books ADD COLUMN chapter_count INTEGER NOT NULL DEFAULT 0;";
        await migration.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }
}

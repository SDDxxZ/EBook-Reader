using BookReader.Core.Models;
using BookReader.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BookReader.Core.Tests;

public sealed class ReaderDatabaseTests
{
    [Fact]
    public async Task PersistsBooksProgressBookmarksAndSettings()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bookreader-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var database = new ReaderDatabase(Path.Combine(directory, "library.db"));
            var book = new Book("book-id", Path.Combine(directory, "book.epub"), BookFormat.Epub,
                "Test book", "Test author", null, new Metadata("Test book", "Test author"),
                [new Chapter("one", "One", "<p>text</p>"), new Chapter("two", "Two", "<p>text</p>")],
                Array.Empty<TocItem>());

            await database.AddBookAsync(book);
            await database.SaveProgressAsync(book.Id, 1, 0.5);
            await database.AddBookmarkAsync(new Bookmark("bookmark-id", book.Id, 1, 0.5, "excerpt", DateTime.UtcNow));
            await database.SaveSettingsAsync(new ReaderSettings(
                Theme: "sepia", FontSize: 22, JustifyText: false, TwoPageSpread: true));

            var savedBook = Assert.Single(await database.GetBooksAsync());
            var progress = await database.GetProgressAsync(book.Id);
            var bookmark = Assert.Single(await database.GetBookmarksAsync(book.Id));
            var settings = await database.GetSettingsAsync();

            Assert.Equal(75, savedBook.Progress, precision: 2);
            Assert.Equal(1, progress?.ChapterIndex);
            Assert.Equal(0.5, progress?.Position);
            Assert.Equal("excerpt", bookmark.Excerpt);
            Assert.Equal("sepia", settings.Theme);
            Assert.Equal(22, settings.FontSize);
            Assert.False(settings.JustifyText);
            Assert.True(settings.TwoPageSpread);

            await database.RemoveBookAsync(book.Id);
            Assert.Empty(await database.GetBooksAsync());
            Assert.Empty(await database.GetBookmarksAsync(book.Id));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }
}

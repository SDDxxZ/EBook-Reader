using System.IO;
using BookReader.Core.Models;
using BookReader.Core.Parsing;
using BookReader.Core.Storage;
using Windows.Storage;

namespace BookReader.App.Services;

public sealed class BookLibraryService(ReaderDatabase database)
{
    private static readonly string BooksFolder = AppStoragePaths.BooksFolder;

    public async Task<Book> ImportAsync(StorageFile source, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(source.Name).ToLowerInvariant();
        if (extension is not (".epub" or ".fb2"))
            throw new BookParseException("Поддерживаются только файлы EPUB и FB2.");

        Directory.CreateDirectory(BooksFolder);
        var storedPath = Path.Combine(BooksFolder, $"{Guid.NewGuid():N}{extension}");
        StorageFile? copiedFile = null;
        try
        {
            copiedFile = await source.CopyAsync(
                await StorageFolder.GetFolderFromPathAsync(BooksFolder),
                Path.GetFileName(storedPath),
                NameCollisionOption.FailIfExists);
            var book = await BookParser.ParseAsync(copiedFile.Path, cancellationToken);
            await database.AddBookAsync(book, cancellationToken);
            return book;
        }
        catch
        {
            if (copiedFile is not null)
                await copiedFile.DeleteAsync();
            throw;
        }
    }

    public async Task<Book> OpenAsync(LibraryBook item, CancellationToken cancellationToken = default)
    {
        var book = await BookParser.ParseAsync(item.FilePath, cancellationToken);
        return book with { Id = item.Id };
    }

    public async Task RemoveAsync(LibraryBook item, CancellationToken cancellationToken = default)
    {
        await database.RemoveBookAsync(item.Id, cancellationToken);
        var root = Path.GetFullPath(BooksFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(item.FilePath);
        if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            await (await StorageFile.GetFileFromPathAsync(path)).DeleteAsync();
    }
}

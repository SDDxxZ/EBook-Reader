using BookReader.Core.Models;

namespace BookReader.Core.Parsing;

public static class BookParser
{
    public static async Task<Book> ParseAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var book = extension.ToLowerInvariant() switch
        {
            ".epub" => await EpubParser.ParseAsync(stream, cancellationToken),
            ".fb2" => await Fb2Parser.ParseAsync(stream, cancellationToken),
            _ => throw new BookParseException("Поддерживаются только файлы EPUB и FB2.")
        };
        return book with { FilePath = path };
    }
}

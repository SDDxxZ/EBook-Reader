namespace BookReader.Core.Models;

public enum BookFormat
{
    Epub,
    Fb2
}

public sealed record Metadata(
    string? Title,
    string? Author,
    string? Language = null,
    string? Publisher = null,
    string? Description = null,
    string? Identifier = null);

public sealed record Chapter(string Id, string Title, string ContentHtml);

public sealed record TocItem(string Id, string Title, int ChapterIndex, IReadOnlyList<TocItem> Children);

public sealed record Book(
    string Id,
    string FilePath,
    BookFormat Format,
    string Title,
    string Author,
    string? CoverDataUrl,
    Metadata Metadata,
    IReadOnlyList<Chapter> Chapters,
    IReadOnlyList<TocItem> Toc);

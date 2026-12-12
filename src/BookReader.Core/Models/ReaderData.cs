namespace BookReader.Core.Models;

public sealed record LibraryBook(
    string Id,
    string FilePath,
    BookFormat Format,
    string Title,
    string Author,
    string? CoverDataUrl,
    DateTime AddedAtUtc,
    double Progress)
{
    public string ProgressLabel => $"{Progress:F0}%";
}

public sealed record ReadingProgress(
    string BookId,
    int ChapterIndex,
    double Position,
    DateTime UpdatedAtUtc);

public sealed record Bookmark(
    string Id,
    string BookId,
    int ChapterIndex,
    double Position,
    string? Excerpt,
    DateTime CreatedAtUtc);

public sealed record ReaderSettings(
    string Theme = "system",
    string FontFamily = "Georgia",
    double FontSize = 19,
    double LineHeight = 1.65,
    double Margin = 48,
    double ContentWidth = 760,
    string Layout = "scroll",
    bool JustifyText = true,
    bool TwoPageSpread = false);

using System.Collections.ObjectModel;
using System.Net;
using System.Text.RegularExpressions;
using BookReader.Core.Models;
using BookReader.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BookReader.App.ViewModels;

public partial class ReaderViewModel(ReaderDatabase database) : ObservableObject
{
    private Book? _book;
    private ReaderSettings _settings = new();

    public ObservableCollection<TocItem> Toc { get; } = [];
    public ObservableCollection<Bookmark> Bookmarks { get; } = [];

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private string chapterTitle = string.Empty;

    [ObservableProperty]
    private string selectedText = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [ObservableProperty]
    private string findText = string.Empty;

    [ObservableProperty]
    private int chapterIndex;

    [ObservableProperty]
    private double position;

    [ObservableProperty]
    private string pageCounter = string.Empty;

    public string ContentHtml => _book?.Chapters.ElementAtOrDefault(ChapterIndex)?.ContentHtml ?? string.Empty;
    public int ChapterCount => _book?.Chapters.Count ?? 0;
    public IReadOnlyList<Chapter> Chapters => _book?.Chapters ?? Array.Empty<Chapter>();
    public string ChapterCounter => ChapterCount == 0 ? string.Empty : $"{ChapterIndex + 1} / {ChapterCount}";
    public bool CanGoPreviousChapter => ChapterIndex > 0;
    public bool CanGoNextChapter => ChapterIndex + 1 < ChapterCount;
    public ReaderSettings Settings => _settings;
    public string BookId => _book?.Id ?? string.Empty;
    public string BookLanguage => _book?.Metadata.Language ?? "ru";

    public void UpdatePageCounter(int current, int total)
    {
        PageCounter = _settings.Layout == "pages" && total > 0
            ? $"{Math.Clamp(current, 1, total)} / {total}"
            : string.Empty;
    }

    public async Task LoadAsync(Book book)
    {
        _book = book;
        Title = book.Title;
        ErrorMessage = string.Empty;
        _settings = await database.GetSettingsAsync();
        PageCounter = string.Empty;
        Toc.Clear();
        if (book.Toc.Count > 0)
        {
            AddTocItems(book.Toc);
        }
        else
        {
            for (var index = 0; index < book.Chapters.Count; index++)
            {
                var chapter = book.Chapters[index];
                Toc.Add(new TocItem($"toc-{index}", chapter.Title, index, Array.Empty<TocItem>()));
            }
        }

        var progress = await database.GetProgressAsync(book.Id);
        ChapterIndex = Math.Clamp(progress?.ChapterIndex ?? 0, 0, Math.Max(0, book.Chapters.Count - 1));
        Position = Math.Clamp(progress?.Position ?? 0, 0, 1);
        await RefreshBookmarksAsync();
        OnPropertyChanged(nameof(ContentHtml));
        OnPropertyChanged(nameof(ChapterCount));
        OnPropertyChanged(nameof(ChapterCounter));
        OnPropertyChanged(nameof(CanGoPreviousChapter));
        OnPropertyChanged(nameof(CanGoNextChapter));
    }

    public async Task GoToChapterAsync(int index)
    {
        if (_book is null || index < 0 || index >= _book.Chapters.Count)
            return;
        ChapterIndex = index;
        Position = 0;
        PageCounter = string.Empty;
        ChapterTitle = _book.Chapters[index].Title;
        OnPropertyChanged(nameof(ContentHtml));
        OnPropertyChanged(nameof(ChapterCounter));
        OnPropertyChanged(nameof(CanGoPreviousChapter));
        OnPropertyChanged(nameof(CanGoNextChapter));
        await SaveProgressAsync();
    }

    public async Task SavePositionAsync(double position)
    {
        Position = Math.Clamp(position, 0, 1);
        await SaveProgressAsync();
    }

    public async Task AddBookmarkAsync()
    {
        if (_book is null)
            return;
        await database.AddBookmarkAsync(new Bookmark(Guid.NewGuid().ToString("N"), _book.Id, ChapterIndex, Position,
            string.IsNullOrWhiteSpace(SelectedText)
                ? ChapterTitle
                : SelectedText[..Math.Min(SelectedText.Length, 240)],
            DateTime.UtcNow));
        await RefreshBookmarksAsync();
    }

    public async Task DeleteBookmarkAsync(Bookmark bookmark)
    {
        await database.RemoveBookmarkAsync(bookmark.Id);
        await RefreshBookmarksAsync();
    }

    public async Task RestoreBookmarkAsync(Bookmark bookmark)
    {
        await GoToChapterAsync(bookmark.ChapterIndex);
        Position = bookmark.Position;
        await SaveProgressAsync();
        OnPropertyChanged(nameof(Position));
    }

    public int? FindNextChapter(string query)
    {
        if (_book is null || string.IsNullOrWhiteSpace(query))
            return null;
        for (var offset = 1; offset <= _book.Chapters.Count; offset++)
        {
            var index = (ChapterIndex + offset) % _book.Chapters.Count;
            var text = WebUtility.HtmlDecode(Regex.Replace(_book.Chapters[index].ContentHtml, "<[^>]+>", " "));
            if (text.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                return index;
        }
        return null;
    }

    public int? FindAnchorChapter(string id)
    {
        if (_book is null || !Regex.IsMatch(id, "^[A-Za-z0-9_.:-]{1,128}$", RegexOptions.CultureInvariant))
            return null;
        var target = $"id=\"{id}\"";
        var index = _book.Chapters.ToList().FindIndex(chapter =>
            chapter.ContentHtml.Contains(target, StringComparison.Ordinal));
        return index >= 0 ? index : null;
    }

    private void AddTocItems(IEnumerable<TocItem> items)
    {
        foreach (var item in items)
        {
            Toc.Add(item);
            AddTocItems(item.Children);
        }
    }

    private async Task SaveProgressAsync()
    {
        if (_book is not null)
            await database.SaveProgressAsync(_book.Id, ChapterIndex, Position);
    }

    private async Task RefreshBookmarksAsync()
    {
        Bookmarks.Clear();
        if (_book is null)
            return;
        foreach (var bookmark in await database.GetBookmarksAsync(_book.Id))
            Bookmarks.Add(bookmark);
    }
}

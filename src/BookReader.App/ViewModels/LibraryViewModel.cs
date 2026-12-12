using System.Collections.ObjectModel;
using BookReader.App.Services;
using BookReader.Core.Models;
using BookReader.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.Storage;

namespace BookReader.App.ViewModels;

public partial class LibraryViewModel(BookLibraryService library, ReaderDatabase database) : ObservableObject
{
    private IReadOnlyList<LibraryBook> _allBooks = Array.Empty<LibraryBook>();

    public ObservableCollection<LibraryBook> VisibleBooks { get; } = [];

    public bool IsLibraryEmpty => _allBooks.Count == 0;
    public bool HasNoSearchResults => _allBooks.Count > 0 && VisibleBooks.Count == 0;

    [ObservableProperty]
    private string searchQuery = string.Empty;

    [ObservableProperty]
    private string sortMode = "title";

    [ObservableProperty]
    private string errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [ObservableProperty]
    private bool isBusy;

    public bool CanAddBook => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanAddBook));
    partial void OnSearchQueryChanged(string value) => RefreshBooks();
    partial void OnSortModeChanged(string value) => RefreshBooks();

    [RelayCommand]
    public async Task InitializeAsync()
    {
        try
        {
            await database.InitializeAsync();
            _allBooks = await database.GetBooksAsync();
            RefreshBooks();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Не удалось открыть библиотеку: {exception.Message}";
        }
    }

    public async Task<Book?> ImportFileAsync(StorageFile file)
    {
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            var book = await library.ImportAsync(file);
            _allBooks = await database.GetBooksAsync();
            RefreshBooks();
            return book;
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Не удалось добавить «{file.Name}»: {exception.Message}";
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<Book?> OpenBookAsync(LibraryBook item)
    {
        try
        {
            ErrorMessage = string.Empty;
            return await library.OpenAsync(item);
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Не удалось открыть «{item.Title}»: {exception.Message}";
            return null;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(LibraryBook item)
    {
        try
        {
            ErrorMessage = string.Empty;
            await library.RemoveAsync(item);
            _allBooks = await database.GetBooksAsync();
            RefreshBooks();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Не удалось удалить книгу: {exception.Message}";
        }
    }

    private void RefreshBooks()
    {
        var query = SearchQuery.Trim();
        var filtered = _allBooks.Where(book =>
            query.Length == 0 ||
            book.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            book.Author.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        filtered = SortMode switch
        {
            "author" => filtered.OrderBy(book => book.Author, StringComparer.CurrentCultureIgnoreCase),
            "recent" => filtered.OrderByDescending(book => book.AddedAtUtc),
            "progress" => filtered.OrderByDescending(book => book.Progress),
            _ => filtered.OrderBy(book => book.Title, StringComparer.CurrentCultureIgnoreCase)
        };
        VisibleBooks.Clear();
        foreach (var book in filtered)
            VisibleBooks.Add(book);
        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasNoSearchResults));
    }
}

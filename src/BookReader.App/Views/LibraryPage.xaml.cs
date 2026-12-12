using BookReader.App.ViewModels;
using BookReader.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BookReader.App.Views;

public sealed partial class LibraryPage : Page
{
    public LibraryViewModel ViewModel { get; }
    public event Action<Book>? BookSelected;

    public LibraryPage(LibraryViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DataContext = ViewModel;
        Loaded += async (_, _) => await ViewModel.InitializeCommand.ExecuteAsync(null);
    }

    public async Task<Book?> ImportFileAsync(StorageFile file)
    {
        var book = await ViewModel.ImportFileAsync(file);
        if (book is not null)
            BookSelected?.Invoke(book);
        return book;
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".epub");
        picker.FileTypeFilter.Add(".fb2");
        if (App.MainWindowInstance is not null)
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        var files = await picker.PickMultipleFilesAsync();
        foreach (var file in files)
        {
            var book = await ViewModel.ImportFileAsync(file);
            if (book is not null)
                BookSelected?.Invoke(book);
        }
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems)
            ? DataPackageOperation.Copy
            : DataPackageOperation.None;
        e.Handled = true;
    }

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;
        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var file in items.OfType<StorageFile>().Where(file =>
                     Path.GetExtension(file.Name).Equals(".epub", StringComparison.OrdinalIgnoreCase) ||
                     Path.GetExtension(file.Name).Equals(".fb2", StringComparison.OrdinalIgnoreCase)))
        {
            var book = await ViewModel.ImportFileAsync(file);
            if (book is not null)
                BookSelected?.Invoke(book);
        }
    }

    private async void OpenBook_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LibraryBook item })
            return;
        var book = await ViewModel.OpenBookAsync(item);
        if (book is not null)
            BookSelected?.Invoke(book);
    }

    private async void DeleteBook_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryBook item })
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Удалить книгу?",
                Content = $"«{item.Title}» и её локальная копия будут удалены вместе с закладками и прогрессом чтения.",
                PrimaryButtonText = "Удалить",
                CloseButtonText = "Отмена",
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
            await ViewModel.DeleteCommand.ExecuteAsync(item);
        }
    }

    private async void CoverImage_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image image || image.DataContext is not LibraryBook { CoverDataUrl: { } dataUrl })
            return;
        var separator = dataUrl.IndexOf(',');
        if (separator < 0 || !dataUrl[..separator].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            var bytes = Convert.FromBase64String(dataUrl[(separator + 1)..]);
            using var stream = new InMemoryRandomAccessStream();
            using (var output = stream.GetOutputStreamAt(0))
            using (var writer = new DataWriter(output))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await output.FlushAsync();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (image.DataContext is LibraryBook current && current.CoverDataUrl == dataUrl)
                image.Source = bitmap;
        }
        catch (Exception exception)
        {
            var title = image.DataContext is LibraryBook book ? book.Title : string.Empty;
            ViewModel.ErrorMessage = $"Не удалось показать обложку «{title}»: {exception.Message}";
        }
    }
}

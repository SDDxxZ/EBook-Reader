using BookReader.App.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.IO;
using Windows.Storage;
using WinRT.Interop;

namespace BookReader.App;

public sealed partial class MainWindow : Window
{
    private readonly IServiceProvider _services;
    private AppWindow? _appWindow;
    private bool _isFullScreen;

    public MainWindow(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        App.MainWindowInstance = this;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        var handle = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle));
        _appWindow.Title = "Reader";
        _appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        _appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        Navigation.SelectedItem = Navigation.MenuItems[0];
        ShowLibrary();
    }

    public async Task OpenFilesAsync(IReadOnlyList<StorageFile> files)
    {
        var page = _services.GetRequiredService<LibraryPage>();
        foreach (var file in files)
        {
            var book = await page.ImportFileAsync(file);
            if (book is not null)
            {
                Navigation.SelectedItem = Navigation.MenuItems[0];
                await OpenBookAsync(book);
            }
        }
    }

    public async Task OpenFilePathAsync(string path)
    {
        var page = _services.GetRequiredService<LibraryPage>();
        Navigation.SelectedItem = Navigation.MenuItems[0];
        ViewHost.Content = page;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var book = await page.ImportFileAsync(file);
            if (book is not null)
                await OpenBookAsync(book);
        }
        catch (Exception exception)
        {
            page.ViewModel.ErrorMessage = $"Не удалось открыть «{Path.GetFileName(path)}»: {exception.Message}";
        }
    }

    private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ViewHost.Content = _services.GetRequiredService<SettingsPage>();
            return;
        }
        if (args.SelectedItem is not NavigationViewItem item)
            return;
        if ((string?)item.Tag == "library")
            ShowLibrary();
    }

    public void ShowLibrary()
    {
        var page = _services.GetRequiredService<LibraryPage>();
        page.BookSelected += async book => await OpenBookAsync(book);
        ViewHost.Content = page;
    }

    private async Task OpenBookAsync(BookReader.Core.Models.Book book)
    {
        // Reading is a separate view. Clear the selected library item so clicking
        // Library again always raises SelectionChanged and returns to the list.
        Navigation.SelectedItem = null;
        var page = _services.GetRequiredService<ReaderPage>();
        ViewHost.Content = page;
        await page.OpenBookAsync(book);
    }

    private void Fullscreen_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ToggleFullScreen();
        args.Handled = true;
    }

    public void ToggleFullScreen()
    {
        if (_appWindow is null)
            return;
        _isFullScreen = !_isFullScreen;
        _appWindow.SetPresenter(_isFullScreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
    }
}

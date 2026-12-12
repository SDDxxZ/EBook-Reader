using System.IO;
using BookReader.App.Services;
using BookReader.App.ViewModels;
using BookReader.App.Views;
using BookReader.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.Globalization;
using Microsoft.UI.Xaml;

namespace BookReader.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private MainWindow? _window;
    internal static MainWindow? MainWindowInstance { get; set; }
    private const string DefaultUiLanguage = "ru-RU";
    private static string LanguageFilePath => Path.Combine(AppStoragePaths.LocalFolder, "ui-language.txt");
    public static string UiLanguage { get; private set; } = DefaultUiLanguage;

    public App()
    {
        UiLanguage = LoadUiLanguage();
        ApplicationLanguages.PrimaryLanguageOverride = UiLanguage;
        InitializeComponent();
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(new ReaderDatabase(Path.Combine(AppStoragePaths.LocalFolder, "library.db")));
        serviceCollection.AddSingleton<BookLibraryService>();
        serviceCollection.AddTransient<LibraryViewModel>();
        serviceCollection.AddTransient<ReaderViewModel>();
        serviceCollection.AddTransient<SettingsViewModel>();
        serviceCollection.AddTransient<LibraryPage>();
        serviceCollection.AddTransient<ReaderPage>();
        serviceCollection.AddTransient<SettingsPage>();
        serviceCollection.AddTransient<MainWindow>();
        _services = serviceCollection.BuildServiceProvider();
    }

    private static string LoadUiLanguage()
    {
        try
        {
            var value = File.ReadAllText(LanguageFilePath).Trim();
            return value is "ru-RU" or "en-US" ? value : DefaultUiLanguage;
        }
        catch (IOException)
        {
            return DefaultUiLanguage;
        }
        catch (UnauthorizedAccessException)
        {
            return DefaultUiLanguage;
        }
    }

    public static bool ChangeUiLanguage(string language)
    {
        if (language is not ("ru-RU" or "en-US") || language == UiLanguage)
            return true;

        var oldLanguage = UiLanguage;
        try
        {
            File.WriteAllText(LanguageFilePath, language);
            ApplicationLanguages.PrimaryLanguageOverride = language;
            AppInstance.Restart(string.Empty);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }

        UiLanguage = oldLanguage;
        ApplicationLanguages.PrimaryLanguageOverride = oldLanguage;
        try { File.WriteAllText(LanguageFilePath, oldLanguage); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = _services.GetRequiredService<MainWindow>();
        _window.Activate();

        var bookPath = Environment.GetCommandLineArgs()
            .Skip(1)
            .FirstOrDefault(path =>
            {
                var extension = Path.GetExtension(path);
                return extension.Equals(".epub", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".fb2", StringComparison.OrdinalIgnoreCase);
            });
        if (bookPath is not null)
            await _window.OpenFilePathAsync(bookPath);
    }
}

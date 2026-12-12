using BookReader.Core.Models;
using BookReader.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BookReader.App.ViewModels;

public partial class SettingsViewModel(ReaderDatabase database) : ObservableObject
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    [ObservableProperty]
    private ReaderSettings settings = new();

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public async Task InitializeAsync()
    {
        Settings = await database.GetSettingsAsync();
    }

    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            await database.SaveSettingsAsync(Settings);
            StatusMessage = "Настройки сохранены";
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public async Task UpdateAsync(string? theme = null, string? fontFamily = null, double? fontSize = null,
        double? lineHeight = null, double? margin = null, double? contentWidth = null, string? layout = null,
        bool? justifyText = null, bool? twoPageSpread = null)
    {
        Settings = Settings with
        {
            Theme = theme ?? Settings.Theme,
            FontFamily = fontFamily ?? Settings.FontFamily,
            FontSize = fontSize ?? Settings.FontSize,
            LineHeight = lineHeight ?? Settings.LineHeight,
            Margin = margin ?? Settings.Margin,
            ContentWidth = contentWidth ?? Settings.ContentWidth,
            Layout = layout ?? Settings.Layout,
            JustifyText = justifyText ?? Settings.JustifyText,
            TwoPageSpread = twoPageSpread ?? Settings.TwoPageSpread
        };
        StatusMessage = string.Empty;
        await SaveAsync();
    }
}

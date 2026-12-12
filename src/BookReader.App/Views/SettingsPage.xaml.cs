using BookReader.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace BookReader.App.Views;

public sealed partial class SettingsPage : Page
{
    private bool _initializing;
    private bool _syncingNumericInput;
    private CancellationTokenSource? _sliderSaveCancellation;
    private double? _pendingFontSize;
    private double? _pendingLineHeight;
    private double? _pendingMargin;
    private double? _pendingContentWidth;
    public SettingsViewModel ViewModel { get; }

    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        _initializing = true;
        InitializeComponent();
        SetRange(FontSizeSlider, 12, 40);
        SetRange(FontSizeValue, 12, 40);
        SetRange(LineHeightSlider, 1.1, 2.5);
        SetRange(LineHeightValue, 1.1, 2.5);
        SetRange(MarginSlider, 0, 120);
        SetRange(MarginValue, 0, 120);
        SetRange(WidthSlider, 99, 1400);
        SetRange(WidthValue, 99, 1400);
        DataContext = ViewModel;
        Loaded += async (_, _) => await LoadSettingsAsync();
        Unloaded += SettingsPage_Unloaded;
    }

    private async Task LoadSettingsAsync()
    {
        _initializing = true;
        try
        {
            await ViewModel.InitializeAsync();
            var settings = ViewModel.Settings;
            SetComboValue(LanguagePicker, App.UiLanguage);
            SetComboValue(ThemePicker, settings.Theme);
            SetComboValue(FontPicker, settings.FontFamily);
            SetComboValue(LayoutPicker, settings.Layout);
            JustifyTextCheckBox.IsChecked = settings.JustifyText;
            TwoPageSpreadCheckBox.IsChecked = settings.TwoPageSpread;
            UpdateTwoPageSpreadAvailability();
            FontSizeSlider.Value = settings.FontSize;
            FontSizeValue.Value = settings.FontSize;
            LineHeightSlider.Value = settings.LineHeight;
            LineHeightValue.Value = settings.LineHeight;
            MarginSlider.Value = settings.Margin;
            MarginValue.Value = settings.Margin;
            WidthSlider.Value = settings.ContentWidth;
            WidthValue.Value = settings.ContentWidth;
        }
        catch (Exception exception)
        {
            ViewModel.StatusMessage = $"Не удалось загрузить настройки: {exception.Message}";
        }
        finally
        {
            _initializing = false;
        }
    }

    private static void SetComboValue(ComboBox comboBox, string value)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => (string?)item.Tag == value);
    }

    private static void SetRange(Slider slider, double minimum, double maximum)
    {
        slider.Maximum = maximum;
        slider.Minimum = minimum;
    }

    private static void SetRange(NumberBox numberBox, double minimum, double maximum)
    {
        numberBox.Maximum = maximum;
        numberBox.Minimum = minimum;
    }

    private async Task SaveAsync(string? theme = null, string? fontFamily = null, double? fontSize = null,
        double? lineHeight = null, double? margin = null, double? contentWidth = null, string? layout = null,
        bool? justifyText = null, bool? twoPageSpread = null)
    {
        if (_initializing)
            return;
        try
        {
            await ViewModel.UpdateAsync(theme, fontFamily, fontSize, lineHeight, margin, contentWidth, layout,
                justifyText, twoPageSpread);
        }
        catch (Exception exception)
        {
            ViewModel.StatusMessage = $"Не удалось сохранить настройки: {exception.Message}";
        }
    }

    private async void Theme_Changed(object sender, SelectionChangedEventArgs e) =>
        await SaveAsync(theme: (ThemePicker.SelectedItem as ComboBoxItem)?.Tag as string);

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;
        var language = (LanguagePicker.SelectedItem as ComboBoxItem)?.Tag as string;
        if (language is not null && !App.ChangeUiLanguage(language))
        {
            ViewModel.StatusMessage = App.UiLanguage == "ru-RU"
                ? "Не удалось переключить язык. Перезапустите приложение вручную."
                : "Could not change language. Please restart the app manually.";
            SetComboValue(LanguagePicker, App.UiLanguage);
        }
    }

    private async void Font_Changed(object sender, SelectionChangedEventArgs e) =>
        await SaveAsync(fontFamily: (FontPicker.SelectedItem as ComboBoxItem)?.Tag as string);

    private async void Layout_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateTwoPageSpreadAvailability();
        await SaveAsync(layout: (LayoutPicker.SelectedItem as ComboBoxItem)?.Tag as string);
    }

    private async void JustifyText_Changed(object sender, RoutedEventArgs e) =>
        await SaveAsync(justifyText: JustifyTextCheckBox.IsChecked == true);

    private async void TwoPageSpread_Changed(object sender, RoutedEventArgs e) =>
        await SaveAsync(twoPageSpread: TwoPageSpreadCheckBox.IsChecked == true);

    private void FontSize_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing || _syncingNumericInput)
            return;
        FontSizeValue.Value = e.NewValue;
        ScheduleSliderSave(fontSize: e.NewValue);
    }

    private void LineHeight_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing || _syncingNumericInput)
            return;
        LineHeightValue.Value = e.NewValue;
        ScheduleSliderSave(lineHeight: e.NewValue);
    }

    private void Margin_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing || _syncingNumericInput)
            return;
        MarginValue.Value = e.NewValue;
        ScheduleSliderSave(margin: e.NewValue);
    }

    private void Width_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing || _syncingNumericInput)
            return;
        WidthValue.Value = e.NewValue;
        ScheduleSliderSave(contentWidth: e.NewValue);
    }

    private void FontSizeValue_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e) =>
        UpdateSliderFromNumberBox(FontSizeSlider, e.NewValue, fontSize: e.NewValue);

    private void LineHeightValue_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e) =>
        UpdateSliderFromNumberBox(LineHeightSlider, e.NewValue, lineHeight: e.NewValue);

    private void MarginValue_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e) =>
        UpdateSliderFromNumberBox(MarginSlider, e.NewValue, margin: e.NewValue);

    private void WidthValue_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e) =>
        UpdateSliderFromNumberBox(WidthSlider, e.NewValue, contentWidth: e.NewValue);

    private void UpdateSliderFromNumberBox(Slider slider, double value, double? fontSize = null,
        double? lineHeight = null, double? margin = null, double? contentWidth = null)
    {
        if (_initializing || _syncingNumericInput || !double.IsFinite(value))
            return;
        _syncingNumericInput = true;
        slider.Value = value;
        _syncingNumericInput = false;
        ScheduleSliderSave(fontSize, lineHeight, margin, contentWidth);
    }

    private void ScheduleSliderSave(double? fontSize = null, double? lineHeight = null,
        double? margin = null, double? contentWidth = null)
    {
        if (_initializing)
            return;
        if (fontSize.HasValue)
            _pendingFontSize = fontSize;
        if (lineHeight.HasValue)
            _pendingLineHeight = lineHeight;
        if (margin.HasValue)
            _pendingMargin = margin;
        if (contentWidth.HasValue)
            _pendingContentWidth = contentWidth;
        _sliderSaveCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _sliderSaveCancellation = cancellation;
        _ = SaveSliderSettingsAfterDelayAsync(cancellation);
    }

    private async Task SaveSliderSettingsAfterDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), cancellation.Token);
            if (!ReferenceEquals(_sliderSaveCancellation, cancellation))
                return;
            _sliderSaveCancellation = null;
            await FlushPendingSliderSettingsAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    private async void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        var cancellation = _sliderSaveCancellation;
        if (cancellation is null)
            return;
        cancellation.Cancel();
        _sliderSaveCancellation = null;
        await FlushPendingSliderSettingsAsync();
    }

    private async Task FlushPendingSliderSettingsAsync()
    {
        var fontSize = _pendingFontSize;
        var lineHeight = _pendingLineHeight;
        var margin = _pendingMargin;
        var contentWidth = _pendingContentWidth;
        _pendingFontSize = null;
        _pendingLineHeight = null;
        _pendingMargin = null;
        _pendingContentWidth = null;
        if (fontSize is null && lineHeight is null && margin is null && contentWidth is null)
            return;
        await SaveAsync(fontSize: fontSize, lineHeight: lineHeight, margin: margin, contentWidth: contentWidth);
    }

    private void UpdateTwoPageSpreadAvailability() =>
        TwoPageSpreadCheckBox.IsEnabled =
            (LayoutPicker.SelectedItem as ComboBoxItem)?.Tag as string == "pages";
}

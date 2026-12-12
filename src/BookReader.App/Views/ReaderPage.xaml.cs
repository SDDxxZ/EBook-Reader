using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BookReader.App.ViewModels;
using BookReader.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;

namespace BookReader.App.Views;

public sealed partial class ReaderPage : Page
{
    private bool _changingTocSelection;
    private double _pendingPosition;
    private string? _pendingFindQuery;
    private string? _pendingAnchor;
    private string _lastNavigationKind = "unknown";
    private int _pendingReaderDataNavigations;
    private Task? _webViewInitialization;

    public ReaderViewModel ViewModel { get; }

    public ReaderPage(ReaderViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DataContext = ViewModel;
        ReaderWebView.NavigationCompleted += WebView_NavigationCompleted;
        ReaderRoot.Loaded += async (_, _) =>
        {
            try
            {
                await InitializeWebViewAsync();
            }
            catch (Exception exception)
            {
                ViewModel.ErrorMessage = $"Не удалось запустить защищённую читалку: {exception.Message}";
            }
        };
    }

    public async Task OpenBookAsync(Book book)
    {
        try
        {
            await InitializeWebViewAsync();
            await ViewModel.LoadAsync(book);
            ViewModel.ChapterTitle = book.Chapters.ElementAtOrDefault(ViewModel.ChapterIndex)?.Title ?? string.Empty;
            _changingTocSelection = true;
            TocPicker.SelectedValue = ViewModel.ChapterIndex;
            _changingTocSelection = false;
            RenderChapter();
        }
        catch (Exception exception)
        {
            ViewModel.ErrorMessage = $"Не удалось открыть книгу: {exception.Message}";
        }
    }

    private Task InitializeWebViewAsync() =>
        _webViewInitialization ??= InitializeWebViewCoreAsync();

    private async Task InitializeWebViewCoreAsync()
    {
        await ReaderWebView.EnsureCoreWebView2Async();
        var core = ReaderWebView.CoreWebView2;
        core.Settings.IsScriptEnabled = true;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsWebMessageEnabled = true;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;
        core.AddWebResourceRequestedFilter("*://*/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) =>
        {
            if (args.Request.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                args.Request.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                args.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
        };
        core.NavigationStarting += (_, args) =>
        {
            var isAboutBlank = args.Uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase);
            var isReaderDocument = args.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
                _pendingReaderDataNavigations > 0;
            _lastNavigationKind = isAboutBlank
                ? "about:blank"
                : isReaderDocument
                    ? "data"
                    : Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)
                        ? uri!.Scheme
                        : "invalid";
            if (isReaderDocument)
                _pendingReaderDataNavigations--;
            if (!isAboutBlank && !isReaderDocument)
                args.Cancel = true;
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.WebMessageReceived += Core_WebMessageReceived;
    }

    private void RenderChapter()
    {
        if (ViewModel.ChapterCount == 0 || ReaderWebView.CoreWebView2 is null)
            return;
        _pendingPosition = ViewModel.Position;
        var html = BuildReaderHtml(ViewModel.ContentHtml, ViewModel.Settings, _pendingPosition,
            ViewModel.BookLanguage, ViewModel.ChapterIndex, ViewModel.Chapters);
        _pendingReaderDataNavigations++;
        ReaderWebView.CoreWebView2.NavigateToString(html);
    }

    private static string BuildReaderHtml(string contentHtml, ReaderSettings settings, double position,
        string language, int chapterIndex, IReadOnlyList<Chapter> chapters)
    {
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        var theme = settings.Theme is "light" or "dark" or "sepia" ? settings.Theme : "system";
        var layout = settings.Layout == "pages" ? "pages" : "scroll";
        var font = settings.FontFamily is "Georgia" or "Arial" or "Consolas" ? settings.FontFamily : "Georgia";
        var fontSize = Math.Clamp(settings.FontSize, 12, 40);
        var lineHeight = Math.Clamp(settings.LineHeight, 1.1, 2.5);
        var margin = Math.Clamp(settings.Margin, 0, 120);
        var width = Math.Clamp(settings.ContentWidth, 99, 1400);
        var justifyText = settings.JustifyText ? "true" : "false";
        var twoPageSpread = layout == "pages" && settings.TwoPageSpread ? "true" : "false";
        var fontSizeCss = fontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var lineHeightCss = lineHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var marginCss = margin.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var widthCss = width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Regex.IsMatch(language, "^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant))
            language = "ru";
        var css = $$"""
            :root { color-scheme: light dark; }
            * { box-sizing: border-box; }
            html, body { margin: 0; min-height: 100%; }
            body { font-family: '{{font}}', serif; font-size: {{fontSizeCss}}px; line-height: {{lineHeightCss}}; }
            body[data-theme="light"] { color: #242424; background: #fff; color-scheme: light; }
            body[data-theme="dark"] { color: #e8e8e8; background: #1b1b1b; color-scheme: dark; }
            body[data-theme="sepia"] { color: #433522; background: #f4ecd8; color-scheme: light; }
            #book { max-width: {{widthCss}}px; margin: 0 auto; padding: 32px {{marginCss}}px 72px; text-align: start; }
            #book p { margin: 0 0 1em; text-indent: 1.5em !important; }
            body[data-justify="true"] #book p {
              text-align: justify !important;
              text-justify: inter-word;
              hyphens: auto;
              -webkit-hyphens: auto;
              overflow-wrap: break-word;
            }
            #book :is(h1, h2, h3, h4, h5, h6) { text-align: start !important; text-indent: 0 !important; }
            img { max-width: 100%; height: auto; display: block; margin: 1.5em auto; object-fit: contain; }
            table { display: block; max-width: 100%; overflow-x: auto; border-collapse: collapse; }
            th, td { border: 1px solid currentColor; padding: .35em .6em; }
            pre, code { font-family: Consolas, monospace; white-space: pre; }
            pre { max-width: 100%; overflow-x: auto; padding: 1em; background: rgba(127,127,127,.12); }
            blockquote { margin-inline: 1.5em; opacity: .9; }
            a { color: inherit; }
            body[data-layout="pages"] #book { height: 100vh; max-width: none; margin: 0; column-count: 1; column-width: auto; column-gap: 4rem; overflow-x: auto; overflow-y: hidden; column-fill: auto; scrollbar-width: none; }
            body[data-layout="pages"] #book::-webkit-scrollbar { display: none; }
            body[data-layout="pages"][data-spread="true"] #book { column-count: 2; }
            @media (max-width: 760px) {
              body[data-layout="pages"][data-spread="true"] #book { column-count: 1; }
            }
            body[data-layout="pages"] { overflow: hidden; }
            mark { background: #ffe66d; color: #242424; }
            @media (prefers-color-scheme: dark) {
              body[data-theme="system"] { color: #e8e8e8; background: #1b1b1b; }
            }
            @media (prefers-color-scheme: light) {
              body[data-theme="system"] { color: #242424; background: #fff; }
            }
            """;
        var script = """
            (() => {
              const book = document.getElementById('book');
              const isPaged = () => document.body.dataset.layout === 'pages';
              const getScroller = () => isPaged() ? book : document.scrollingElement;
              const getMaximum = () => {
                const scroller = getScroller();
                return Math.max(0, isPaged()
                  ? scroller.scrollWidth - scroller.clientWidth
                  : scroller.scrollHeight - innerHeight);
              };
              const getPageStep = () => {
                const style = getComputedStyle(book);
                const horizontalPadding = Number.parseFloat(style.paddingLeft) + Number.parseFloat(style.paddingRight);
                const columnGap = Number.parseFloat(style.columnGap);
                return Math.max(1, book.clientWidth - horizontalPadding + columnGap);
              };
              let currentPageIndex = 0;
              const chapterTextLengths = __CHAPTER_TEXT_LENGTHS__;
              let chapterPageTotals;
              const getChapterPageTotals = () => {
                if (chapterPageTotals) return chapterPageTotals;
                const style = getComputedStyle(book);
                const fontSize = Number.parseFloat(style.fontSize);
                const lineHeight = Number.parseFloat(style.lineHeight);
                const horizontalPadding = Number.parseFloat(style.paddingLeft) + Number.parseFloat(style.paddingRight);
                const verticalPadding = Number.parseFloat(style.paddingTop) + Number.parseFloat(style.paddingBottom);
                const charsPerLine = Math.max(1, (book.clientWidth - horizontalPadding) / (fontSize * 0.52));
                const linesPerPage = Math.max(1, (innerHeight - verticalPadding) / lineHeight);
                const charsPerPage = Math.max(80, charsPerLine * linesPerPage * 0.72);
                chapterPageTotals = chapterTextLengths.map(length => Math.max(1, Math.ceil(length / charsPerPage)));
                return chapterPageTotals;
              };
              const getCurrentPageIndex = () => {
                const max = getMaximum();
                const step = getPageStep();
                return book.scrollLeft >= max - 1 ? Math.ceil(max / step) : Math.round(book.scrollLeft / step);
              };
              const sendPageCounter = () => {
                if (!isPaged()) return;
                const chapterPages = getChapterPageTotals()[__CHAPTER__] || 1;
                const total = chapterPageTotals.reduce((sum, pages) => sum + pages, 0);
                const offset = chapterPageTotals.slice(0, __CHAPTER__).reduce((sum, pages) => sum + pages, 0);
                const actualChapterPages = Math.max(1, Math.ceil(getMaximum() / getPageStep()) + 1);
                const localProgress = getCurrentPageIndex() / actualChapterPages;
                const localPage = Math.min(chapterPages, Math.floor(localProgress * chapterPages) + 1);
                const current = Math.min(offset + localPage, total);
                window.chrome.webview.postMessage({type:'page-counter', current, total, chapter:__CHAPTER__});
              };
              const sendPosition = () => {
                const scroller = getScroller();
                const max = getMaximum();
                const current = isPaged() ? scroller.scrollLeft : scroller.scrollTop;
                if (isPaged()) currentPageIndex = getCurrentPageIndex();
                sendPageCounter();
                window.chrome.webview.postMessage({type:'position', value:max > 0 ? current / max : 0, chapter:__CHAPTER__});
              };
              let timer;
              const handleScroll = () => {
                if (isPaged()) currentPageIndex = getCurrentPageIndex();
                if (timer) return;
                timer = setTimeout(() => { timer = null; sendPosition(); }, 600);
              };
              for (const target of new Set([window, book])) {
                target.addEventListener('scroll', handleScroll, {passive:true});
                target.addEventListener('scrollend', sendPosition, {passive:true});
              }
              new ResizeObserver(() => {
                if (!isPaged()) return;
                const step = getPageStep();
                const max = getMaximum();
                currentPageIndex = Math.min(currentPageIndex, Math.ceil(max / step));
                const target = Math.min(currentPageIndex * step, max);
                book.scrollTo(target, 0);
                sendPosition();
              }).observe(book);
              document.addEventListener('selectionchange', () => {
                const text = getSelection()?.toString().trim().slice(0, 3000) || '';
                window.chrome.webview.postMessage({type:'selection', value:text});
              });
              document.addEventListener('click', event => {
                if (!(event.target instanceof Element)) return;
                const link = event.target.closest('a[href^="#"]');
                if (!link) return;
                const id = link.getAttribute('href').slice(1);
                if (id && !document.getElementById(id)) {
                  event.preventDefault();
                  window.chrome.webview.postMessage({type:'anchor', value:id});
                }
              });
              window.readerFind = query => {
                if (!query) return false;
                const found = window.find(query, false, false, true, false, false, false);
                return found;
              };
              window.readerScrollTo = value => {
                const scroller = getScroller();
                const max = getMaximum();
                if (isPaged()) {
                  const step = getPageStep();
                  const target = Math.min(max * value, max);
                  currentPageIndex = target >= max - 1
                    ? Math.ceil(max / step)
                    : Math.round(target / step);
                  scroller.scrollTo(Math.min(currentPageIndex * step, max), 0);
                } else {
                  scroller.scrollTo(0, max * value);
                }
              };
              window.readerMovePage = direction => {
                const scroller = getScroller();
                if (isPaged()) {
                  const step = getPageStep();
                  const max = getMaximum();
                  const lastPageIndex = Math.ceil(max / step);
                  if (direction > 0 && getCurrentPageIndex() >= lastPageIndex) {
                    window.chrome.webview.postMessage({type:'chapter-boundary', direction:1, chapter:__CHAPTER__});
                    return;
                  }
                  if (direction < 0 && getCurrentPageIndex() <= 0) {
                    window.chrome.webview.postMessage({type:'chapter-boundary', direction:-1, chapter:__CHAPTER__});
                    return;
                  }
                  currentPageIndex = Math.max(0, Math.min(getCurrentPageIndex() + direction, lastPageIndex));
                  scroller.scrollTo(Math.min(currentPageIndex * step, max), 0);
                } else {
                  const atEnd = scroller.scrollTop >= scroller.scrollHeight - innerHeight - 1;
                  const atStart = scroller.scrollTop <= 1;
                  if ((direction > 0 && atEnd) || (direction < 0 && atStart)) {
                    window.chrome.webview.postMessage({type:'chapter-boundary', direction, chapter:__CHAPTER__});
                    return;
                  }
                  scroller.scrollBy(0, direction * innerHeight);
                }
              };
              window.readerScrollTo(__POSITION__);
              sendPageCounter();
            })();
            """.Replace("__POSITION__", position.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("__CHAPTER__", chapterIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("__CHAPTER_TEXT_LENGTHS__", JsonSerializer.Serialize(chapters.Select(chapter =>
                    System.Net.WebUtility.HtmlDecode(Regex.Replace(chapter.ContentHtml, "<[^>]+>", " ")).Length)), StringComparison.Ordinal);
        var policy = $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'unsafe-inline'; img-src data:; font-src data:; connect-src 'none'; media-src 'none'; object-src 'none'; frame-src 'none'; form-action 'none'; base-uri 'none'";
        return $$"""
            <!doctype html>
            <html lang="{{language}}"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="{{policy}}">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <style>{{css}}</style></head>
            <body data-theme="{{theme}}" data-layout="{{layout}}" data-justify="{{justifyText}}"
                  data-spread="{{twoPageSpread}}"><main id="book">{{contentHtml}}</main>
            <script nonce="{{nonce}}">{{script}}</script></body></html>
            """;
    }

    private async void WebView_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            ViewModel.ErrorMessage =
                $"Не удалось показать эту главу в защищённом режиме ({args.WebErrorStatus}; {_lastNavigationKind}).";
            return;
        }
        try
        {
            await ReaderWebView.CoreWebView2.ExecuteScriptAsync("window.readerScrollTo && window.readerScrollTo(" +
                _pendingPosition.ToString(System.Globalization.CultureInfo.InvariantCulture) + ");");
            ViewModel.ErrorMessage = string.Empty;
            if (_pendingFindQuery is not null)
            {
                var query = JsonSerializer.Serialize(_pendingFindQuery);
                _pendingFindQuery = null;
                await ReaderWebView.CoreWebView2.ExecuteScriptAsync($"window.readerFind({query});");
            }
            if (_pendingAnchor is not null)
            {
                var anchor = JsonSerializer.Serialize(_pendingAnchor);
                _pendingAnchor = null;
                await ReaderWebView.CoreWebView2.ExecuteScriptAsync(
                    $"document.getElementById({anchor})?.scrollIntoView({{block:'start'}});");
            }
        }
        catch (Exception exception)
        {
            ViewModel.ErrorMessage = $"Не удалось восстановить позицию чтения: {exception.Message}";
        }
    }

    private async void Core_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            if (!args.Source.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Сообщение получено из неизвестного источника.");
            using var message = JsonDocument.Parse(args.WebMessageAsJson);
            var root = message.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "position":
                    if (root.GetProperty("chapter").GetInt32() == ViewModel.ChapterIndex)
                        await ViewModel.SavePositionAsync(root.GetProperty("value").GetDouble());
                    break;
                case "page-counter":
                    if (root.GetProperty("chapter").GetInt32() == ViewModel.ChapterIndex)
                        ViewModel.UpdatePageCounter(root.GetProperty("current").GetInt32(),
                            root.GetProperty("total").GetInt32());
                    break;
                case "chapter-boundary":
                    if (root.GetProperty("chapter").GetInt32() == ViewModel.ChapterIndex)
                    {
                        var direction = root.GetProperty("direction").GetInt32();
                        var targetChapter = ViewModel.ChapterIndex + direction;
                        if (targetChapter >= 0 && targetChapter < ViewModel.ChapterCount)
                        {
                            await ViewModel.GoToChapterAsync(targetChapter);
                            if (direction < 0)
                                await ViewModel.SavePositionAsync(1);
                            _changingTocSelection = true;
                            TocPicker.SelectedValue = targetChapter;
                            _changingTocSelection = false;
                            RenderChapter();
                        }
                    }
                    break;
                case "selection":
                    ViewModel.SelectedText = root.GetProperty("value").GetString() ?? string.Empty;
                    break;
                case "anchor":
                    var target = root.GetProperty("value").GetString();
                    var chapter = target is null ? null : ViewModel.FindAnchorChapter(target);
                    if (target is not null && chapter is not null)
                    {
                        _pendingAnchor = target;
                        await ChangeChapterAsync(chapter.Value);
                    }
                    else
                    {
                        ViewModel.ErrorMessage = "Сноска в книге не найдена.";
                    }
                    break;
            }
        }
        catch (Exception exception)
        {
            ViewModel.ErrorMessage = $"Ошибка сохранения состояния книги: {exception.Message}";
        }
    }

    private async void PreviousChapter_Click(object sender, RoutedEventArgs e) =>
        await ChangeChapterAsync(ViewModel.ChapterIndex - 1);

    private async void NextChapter_Click(object sender, RoutedEventArgs e) =>
        await ChangeChapterAsync(ViewModel.ChapterIndex + 1);

    private async Task ChangeChapterAsync(int index)
    {
        await ViewModel.GoToChapterAsync(index);
        _changingTocSelection = true;
        TocPicker.SelectedValue = ViewModel.ChapterIndex;
        _changingTocSelection = false;
        RenderChapter();
    }

    private async void TocPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_changingTocSelection && TocPicker.SelectedValue is int index)
        {
            await ViewModel.GoToChapterAsync(index);
            RenderChapter();
        }
    }

    private async void AddBookmark_Click(object sender, RoutedEventArgs e) => await ViewModel.AddBookmarkAsync();

    private async void BookmarkPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DeleteBookmarkButton.IsEnabled = BookmarkPicker.SelectedItem is Bookmark;
        if (BookmarkPicker.SelectedItem is Bookmark bookmark)
        {
            await ViewModel.RestoreBookmarkAsync(bookmark);
            RenderChapter();
        }
    }

    private async void DeleteBookmark_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkPicker.SelectedItem is Bookmark bookmark)
        {
            await ViewModel.DeleteBookmarkAsync(bookmark);
            BookmarkPicker.SelectedItem = null;
        }
    }

    private async void FindButton_Click(object sender, RoutedEventArgs e) => await FindAsync();

    private async void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            await FindAsync();
            e.Handled = true;
        }
    }

    private async Task FindAsync()
    {
        if (ReaderWebView.CoreWebView2 is null || string.IsNullOrWhiteSpace(ViewModel.FindText))
            return;
        try
        {
            var query = JsonSerializer.Serialize(ViewModel.FindText);
            var found = await ReaderWebView.CoreWebView2.ExecuteScriptAsync($"window.readerFind({query});");
            if (found == "true")
            {
                ViewModel.ErrorMessage = string.Empty;
                return;
            }
            var nextChapter = ViewModel.FindNextChapter(ViewModel.FindText);
            if (nextChapter is null)
            {
                ViewModel.ErrorMessage = "Совпадений в книге не найдено.";
                return;
            }
            ViewModel.ErrorMessage = string.Empty;
            _pendingFindQuery = ViewModel.FindText;
            await ChangeChapterAsync(nextChapter.Value);
        }
        catch (Exception exception)
        {
            ViewModel.ErrorMessage = $"Ошибка поиска: {exception.Message}";
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindowInstance is not null)
            App.MainWindowInstance.ShowLibrary();
    }

    private async void Find_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        FindBox.Focus(FocusState.Programmatic);
        args.Handled = true;
        await Task.CompletedTask;
    }

    private async void NextPage_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await MovePageAsync(1);
    }

    private async void PreviousPage_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await MovePageAsync(-1);
    }

    private async void NextPage_Click(object sender, RoutedEventArgs e) => await MovePageAsync(1);

    private async void PreviousPage_Click(object sender, RoutedEventArgs e) => await MovePageAsync(-1);

    private async Task MovePageAsync(int direction)
    {
        if (ReaderWebView.CoreWebView2 is not null)
            await ReaderWebView.CoreWebView2.ExecuteScriptAsync(
                $"window.readerMovePage && window.readerMovePage({direction});");
    }

    private void Fullscreen_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        App.MainWindowInstance?.ToggleFullScreen();
        args.Handled = true;
    }

}

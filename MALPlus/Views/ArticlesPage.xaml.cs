using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(InitialWorkMode), "mode")]
public partial class ArticlesPage : ContentPage, ITabSwipeHost
{
    private bool _initialized;
    private ArticlePageWorkMode _currentMode = ArticlePageWorkMode.Articles;
    private ArticlePageWorkMode? _loadedMode;
    public string InitialWorkMode { get; set; }

    private MalArticlesViewModel Vm => (MalArticlesViewModel)BindingContext;

    private static string GetArticleCss()
    {
        var palette = Services.ThemeService.CurrentPalette;
        var bg = palette.Background.ToArgbHex();
        var border = palette.Border.ToArgbHex();
        var thBg = palette.Sheet.ToArgbHex();
        var codeBg = palette.SunkenBg.ToArgbHex();
        var accent = palette.Accent.ToArgbHex();
        return $@"
body{{font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,'Helvetica Neue',Arial,sans-serif;
background:{bg};color:#d4e4f7;line-height:1.6;padding:16px;margin:0;font-size:14px;}}
h1,h2,h3{{color:#FFFFFF;font-weight:600;line-height:1.3;margin:18px 0 10px;}}
h1{{font-size:20px;}} h2{{font-size:17px;}} h3{{font-size:15px;}}
p{{margin:0 0 12px;}}
a{{color:{accent};text-decoration:none;}} a:hover{{text-decoration:underline;}}
img{{max-width:100%!important;height:auto;border-radius:6px;margin:8px 0;background:#000;}}
blockquote{{border-left:3px solid {accent};margin:12px 0;padding:8px 14px;color:#a8c5e0;background:rgba(255,255,255,0.04);}}
cite{{font-style:italic;color:#a8c5e0;}}
ul,ol{{margin:0 0 12px 22px;padding:0;}}
li{{margin:4px 0;}}
table{{border-collapse:collapse;width:auto;min-width:100%;max-width:none;table-layout:auto;margin:12px 0;font-size:12px;}}
td,th{{border:1px solid {border};padding:6px 8px;text-align:left;overflow-wrap:break-word;word-break:break-word;vertical-align:top;}}
.tw{{overflow-x:auto;max-width:100%;-webkit-overflow-scrolling:touch;margin:12px 0;}}
.tw table{{margin:0;}}
.unsupported{{margin:12px 0;padding:12px 14px;border:1px solid {border};border-radius:8px;
            background:rgba(0,102,255,0.05);color:#a8c5e0;font-size:13px;}}
th{{background:{thBg};color:#FFFFFF;}}
img,video,iframe,embed,object{{max-width:100%!important;height:auto;}}
html,body{{max-width:100%;overflow-x:hidden;}}
.intro,.meat{{color:#d4e4f7;}}
hr{{border:none;border-top:1px solid {border};margin:18px 0;}}
pre,code{{background:{codeBg};padding:6px 10px;border-radius:4px;font-size:12px;color:#a8c5e0;white-space:pre-wrap;overflow-wrap:anywhere;}}
";
    }

    public ArticlesPage()
    {
        InitializeComponent();
        // One view model per page. The shared singleton meant every page instance the shell
        // kept alive reacted to the same loading flag, and the last one to finish a load wrote
        // its own feed over the one on screen (tapping ANN left the MAL article list up).
        BindingContext = new MalArticlesViewModel();
        Vm.OpenWebView += OnOpenWebView;
        NewsList.Scrolled += OnListScrolled;
#if WINDOWS
        // ANN's image CDN rejects the WebView2 (Edge) user agent with 403; a plain Chrome one
        // loads the pictures inside the story.
        MALPlus.Services.VideoWebViewHelper.SetWindowsUserAgent(ArticleWebView,
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
#endif
        // The list is fed from code rather than from a binding: on Windows the first assignment
        // after a tab change is swallowed, and re-applying it on the next layout pass is what
        // makes the new feed appear (the same thing the refresh button does).
        NewsList.ItemsSource = Vm.Articles;
        Vm.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName != nameof(MalArticlesViewModel.Articles))
                return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                NewsList.ItemsSource = null;
                MainThread.BeginInvokeOnMainThread(() =>
                    NewsList.ItemsSource = Vm.Articles.ToList());
            });
        };
    }

    // Static because the page is rebuilt every time it is opened: an instance field dies with the
    // page that set it, which is exactly why the position was never restored. The tab is kept
    // with it, because coming back to the flyout entry reopens whatever feed that entry points
    // at, and landing on a different feed than the one that was left is just as disorienting as
    // losing the place.
    private static int _savedScrollIndex = -1;
    private static ArticlePageWorkMode? _savedScrollMode;
    private static ArticlePageWorkMode? _lastVisitedMode;

    private int _firstVisibleIndex;

    private bool _subscribedImageEvents;

    private void OnImageDownloaded(string url)
    {
        if (string.IsNullOrEmpty(url))
            return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var items = Vm?.Articles;
            if (items == null)
                return;
            foreach (var item in items)
            {
                if (string.Equals(item?.ImgUrl, url, StringComparison.Ordinal))
                    item.NotifyImgRefreshed();
            }
        });
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_subscribedImageEvents)
        {
            _subscribedImageEvents = true;
            MALPlus.Converters.StringToImageSourceConverter.ImageDownloaded += OnImageDownloaded;
        }
        if (_initialized)
        {
            // The shell reuses this page instance. A new navigation may still ask for a
            // different feed ("articles?mode=AnnNews"), and returning early would keep the
            // previous list under the new tab.
            var requested = ResolveWorkMode(InitialWorkMode);
            if (!string.IsNullOrWhiteSpace(InitialWorkMode) && requested != _loadedMode && Vm?.PendingArticle == null)
            {
                _currentMode = requested;
                _loadedMode = requested;
                _firstVisibleIndex = 0;
                _savedScrollIndex = -1;
                _savedScrollMode = null;
                _lastVisitedMode = requested;
                Vm.Init(MakeArgs(requested), true);
                HighlightTab(requested);
                return;
            }
            // Same feed: the list is still loaded, so only the position is missing.
            RestoreListScroll();
            return;
        }
        _initialized = true;
        try
        {
            var hasExplicitMode = !string.IsNullOrWhiteSpace(InitialWorkMode);
            var requested = ResolveWorkMode(InitialWorkMode);
            _currentMode = hasExplicitMode ? requested : (_lastVisitedMode ?? requested);
            _loadedMode = _currentMode;
            _lastVisitedMode = _currentMode;
            HighlightTab(_currentMode);
            Vm.Init(MakeArgs(_currentMode));
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(200);
                if (!Vm.LoadingVisibility) break;
            }
            HighlightTab(_currentMode);
            RestoreListScroll();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Articles", "MALPLUS ArticlesPage Init failed: " + ex.Message);
        }
    }

// Nothing to do here: navigating away through the flyout does not raise this event on the
    // page, which is why both the remembered feed and the place are kept as they change
    // instead. Kept because a shell back navigation does raise it, and then the mode is
    // remembered even if the reader never scrolled a single row.
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_subscribedImageEvents)
        {
            _subscribedImageEvents = false;
            MALPlus.Converters.StringToImageSourceConverter.ImageDownloaded -= OnImageDownloaded;
        }
        _lastVisitedMode = _currentMode;
        _savedScrollIndex = _firstVisibleIndex;
        _savedScrollMode = _currentMode;
    }

private void OnListScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        if (e.FirstVisibleItemIndex < 0)
            return;

        _firstVisibleIndex = e.FirstVisibleItemIndex;
        // Saved as it changes rather than on the way out: OnDisappearing is not raised when the
        // flyout navigates away from this page, so a save there never ran and the place was
        // always lost.
        _savedScrollIndex = e.FirstVisibleItemIndex;
        _savedScrollMode = _currentMode;
        _lastVisitedMode = _currentMode;
    }

private async void RestoreListScroll()
    {
        var target = _savedScrollIndex;
        if (target <= 0 || NewsList == null || _savedScrollMode != _currentMode)
            return;

        _savedScrollIndex = -1;
        try
        {
            // The collection has to be populated before an index means anything, and a scroll to
            // an item that is not there yet is a no-op, so it is retried for a few seconds.
            for (var attempt = 0; attempt < 12; attempt++)
            {
                await Task.Delay(250);
                var count = Vm?.Articles?.Count ?? 0;
                if (count == 0 || target >= count)
                    continue;
                NewsList.ScrollTo(target, position: ScrollToPosition.Start, animate: false);
                _firstVisibleIndex = target;
                return;
            }
        }
        catch (Exception)
        {
        }
    }

    private static ArticlePageWorkMode ResolveWorkMode(string s)
    {
        if (string.Equals(s, "News", StringComparison.OrdinalIgnoreCase)) return ArticlePageWorkMode.News;
        if (string.Equals(s, "AnnNews", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "ANN", StringComparison.OrdinalIgnoreCase)) return ArticlePageWorkMode.AnnNews;
        return ArticlePageWorkMode.Articles;
    }

    private static MalArticlesPageNavigationArgs MakeArgs(ArticlePageWorkMode mode) => new()
    {
        WorkMode = mode,
        Source = PageIndex.PageMore
    };

    private void OnWorkModeClicked(object sender, EventArgs e)
    {
        try
        {
            if (sender is Button b && b.CommandParameter is string s)
            {
                _currentMode = ResolveWorkMode(s);
                _loadedMode = _currentMode;
                // A different feed starts at the top; keeping the old offset would land the
                // reader in the middle of an unrelated list.
                _firstVisibleIndex = 0;
                _savedScrollIndex = -1;
                _savedScrollMode = null;
                _lastVisitedMode = _currentMode;
                Vm.Init(MakeArgs(_currentMode), true);
                HighlightTab(_currentMode);
            }
        }
        catch { }
    }

    private void HighlightTab(ArticlePageWorkMode mode)
    {
        TabChipHelper.ApplyStyle(ArticlesTab, mode == ArticlePageWorkMode.Articles);
        TabChipHelper.ApplyStyle(NewsTab, mode == ArticlePageWorkMode.News);
        TabChipHelper.ApplyStyle(AnnTab, mode == ArticlePageWorkMode.AnnNews);
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (Vm?.PendingArticle != null)
            return false;

        var modes = new[] { ArticlePageWorkMode.Articles, ArticlePageWorkMode.News, ArticlePageWorkMode.AnnNews };
        var idx = Array.IndexOf(modes, _currentMode);
        if (idx < 0) idx = 0;
        var nextIdx = idx + (direction > 0 ? 1 : -1);
        if (nextIdx < 0 || nextIdx >= modes.Length)
            return false;

        var targetMode = modes[nextIdx];
        _currentMode = targetMode;
        _loadedMode = targetMode;
        _firstVisibleIndex = 0;
        _savedScrollIndex = -1;
        _savedScrollMode = null;
        _lastVisitedMode = _currentMode;
        Vm.Init(MakeArgs(_currentMode), true);
        HighlightTab(_currentMode);
        return true;
    }

    private void OnArticleTapped(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is MalNewsUnitModel item)
            {
                ((CollectionView)sender).SelectedItem = null;
                Vm.LoadArticleCommand.Execute(item);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Articles", "MALPLUS article nav failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Gives a normal table its own horizontal scroll box. Done here rather than in each query
    ///     so MAL and ANN articles get it at once, and after the body is cached, so it costs
    ///     nothing on repeat visits.
    ///     A table that only works with the site's own javascript is replaced by a link instead:
    ///     wrapped in a scroll box it renders as a tall empty rectangle, which reads as a bug.
    /// </summary>
    private static string WrapTables(string html, string articleUrl)
    {
        if (string.IsNullOrEmpty(html) || html.IndexOf("<table", StringComparison.OrdinalIgnoreCase) < 0)
            return html;
        try
        {
            return System.Text.RegularExpressions.Regex.Replace(
                html,
                "<table\\b[^>]*>[\\s\\S]*?</table>",
                match => NeedsItsOwnPage(match.Value)
                    ? "<div class=\"unsupported\">This chart needs ANN's own page to draw. " +
                      (string.IsNullOrEmpty(articleUrl)
                          ? string.Empty
                          : "<a href=\"" + articleUrl + "\">Open it on ANN</a>") +
                      "</div>"
                    : "<div class=\"tw\">" + match.Value + "</div>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        catch (Exception)
        {
            return html;
        }
    }

    private static bool NeedsItsOwnPage(string table)
    {
        // The ranking charts are drawn into a canvas and the marks are absolutely positioned divs
        // whose coordinates only mean something with ANN's own stylesheet.
        return table.IndexOf("<canvas", StringComparison.OrdinalIgnoreCase) >= 0
               || System.Text.RegularExpressions.Regex.IsMatch(table, "position\\s*:\\s*absolute",
                   System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private void OnOpenWebView(string html, MalNewsUnitModel model)
    {
        try
        {
            // Relative images need the right base URL: MAL content lives on
            // myanimelist.net and ANN content on animenewsnetwork.com.
            var baseUrl = model?.Source == "ANN"
                ? "https://www.animenewsnetwork.com"
                : "https://myanimelist.net";

            // Resolve every relative link and picture against the story itself, then rewrite the
            // YouTube iframes: on Windows the document is served from our own origin, so the
            // player needs the canonical embed URL to boot (error 153 otherwise).
            var articleUrl = !string.IsNullOrWhiteSpace(model?.Url) ? model.Url : baseUrl;
            var body = MALPlus.Services.ArticleHtmlPreparer.Prepare(
                WrapTables(html, model?.Url), articleUrl);

            var wrapped = "<html><head><meta charset='utf-8'/>" +
                          "<meta name='viewport' content='width=device-width,initial-scale=1'/>" +
                          "<style>" + GetArticleCss() + "</style></head><body>" + body + "</body></html>";
            MainThread.BeginInvokeOnMainThread(() =>
            {
                ArticleWebView.IsVisible = true;
#if WINDOWS
                // HtmlWebViewSource turns into a data: document on Windows, which has no origin
                // YouTube or the ANN image CDN can work with. Serve it from the same virtual
                // https origin the trailer overlay uses instead.
                MALPlus.Services.VideoWebViewHelper.LoadHtml(ArticleWebView, wrapped);
#else
                ArticleWebView.Source = new HtmlWebViewSource { Html = wrapped, BaseUrl = baseUrl };
#endif
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("Articles", "MALPLUS article html load failed: " + ex.Message);
        }
    }


    private void OnBackToListTapped(object sender, TappedEventArgs e)
    {
        ReturnToList();
    }

    /// <summary>
    ///     Back from an open article has to go back to the list, not pop the page
    ///     and leave the web view half torn down (that left the app stuck). The
    ///     system back button is intercepted for the same reason.
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
        if (Vm != null && Vm.PendingArticle != null)
        {
            ReturnToList();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private void ReturnToList()
    {
        try
        {
            Vm.PendingArticle = null;
            Vm.CurrentNews = -1;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    ArticleWebView.IsVisible = false;
                    ArticleWebView.Source = new HtmlWebViewSource { Html = "<html><body></body></html>" };
                }
                catch { }
            });
        }
        catch { }
    }

    private async void OnShareTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (sender is Button b && b.CommandParameter is MalNewsUnitModel item)
            {
                await Share.RequestAsync(new ShareTextRequest
                {
                    Text = item.Title + "\n" + item.Url,
                    Title = "Share article"
                });
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Articles", "MALPLUS share failed: " + ex.Message);
        }
    }

    private void OnRefreshing(object sender, EventArgs e)
    {
        try
        {
            Vm.Init(MakeArgs(_currentMode), true);
        }
        catch { }
        finally
        {
            // Nothing else puts the arrow away now that IsRefreshing is not bound.
            ArticlesRefresh.IsRefreshing = false;
        }
    }
}

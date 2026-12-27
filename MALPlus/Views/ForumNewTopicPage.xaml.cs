using MALPlus.Models.Enums;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Forums;
using MALPlus.XShared.Utils;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(BoardId), "board")]
  [QueryProperty(nameof(MediaId), "anime")]
  [QueryProperty(nameof(MediaTitle), "title")]
  [QueryProperty(nameof(IsManga), "manga")]
  public partial class ForumNewTopicPage : ContentPage
  {
      private bool _initialized;
      public string BoardId { get; set; }

      /// <summary>
      ///     Set when the composer was opened from an entry's own discussion board rather than one
      ///     of the global boards. MAL posts there under the media id, and the board number means
      ///     nothing there, so the two are exclusive and the media id wins.
      /// </summary>
      public string MediaId { get; set; }

      public string MediaTitle { get; set; }
      public string IsManga { get; set; }
  
      private ForumNewTopicViewModel Vm => (ForumNewTopicViewModel)BindingContext;
  
      public ForumNewTopicPage()
      {
          InitializeComponent();
          BindingContext = ViewModelLocator.ForumsNewTopic;
      }

    private (string Name, string AvatarUrl) PreviewAuthor()
    {
        var name = Credentials.UserName;
        string avatar = null;
        try
        {
            var user = ViewModelLocator.ProfilePage?.CurrentData?.User;
            if (user != null && !string.IsNullOrWhiteSpace(user.ImgUrl) &&
                string.Equals(user.Name, name, StringComparison.OrdinalIgnoreCase))
                avatar = user.ImgUrl;
        }
        catch { }
        return (name, avatar);
    }

    // Resize the preview WebView to its content instead of a fixed box.
    private async void MeasurePreviewHeight(WebView webView)
    {
        if (webView == null)
            return;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var result = await webView.EvaluateJavaScriptAsync(
                    "Math.max(document.body?document.body.scrollHeight:0,document.documentElement?document.documentElement.scrollHeight:0)");
                var cleaned = result?.Trim().Trim('"');
                if (double.TryParse(cleaned, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var height) && height > 0)
                {
                    var clamped = Math.Clamp(height, 72, 520);
                    MainThread.BeginInvokeOnMainThread(() => webView.HeightRequest = clamped);
                }
            }
            catch { }
            await Task.Delay(attempt == 0 ? 400 : 800);
        }
    }

    private WebView _previewWebView;

    private WebView EnsurePreviewWebView()
    {
        if (_previewWebView == null && PreviewWebViewHost != null)
        {
            _previewWebView = new WebView
            {
                HeightRequest = 120,
                BackgroundColor = Colors.Transparent
            };
            PreviewWebViewHost.Content = _previewWebView;
        }
        return _previewWebView;
    }

    private void OnUpdatePreview(object sender, string html)
    {
        // The VM sends an HTML fragment: render it in a WebView (like the
        // reply preview) instead of showing raw tags in a Label.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var webView = EnsurePreviewWebView();
            if (webView == null)
                return;
            // Same stylesheet + message-card markup as the topic view.
            var (authorName, authorAvatar) = PreviewAuthor();
            var body = MALPlus.XShared.Comm.MagicalRawQueries.Forums.ForumTopicQueries.BuildPostPreviewHtml(html, authorName, authorAvatar, 1);
            webView.Source = new HtmlWebViewSource { Html = body, BaseUrl = "https://myanimelist.net/" };
            MeasurePreviewHeight(webView);
        });
    }

protected override void OnAppearing()
      {
          base.OnAppearing();
          Vm.UpdatePreview -= OnUpdatePreview;
          Vm.UpdatePreview += OnUpdatePreview;
          if (_initialized) return;
          _initialized = true;
          try
          {
              if (int.TryParse(MediaId, out var mediaId) && mediaId > 0)
              {
                  var manga = string.Equals(IsManga, "true", StringComparison.OrdinalIgnoreCase);
                  Vm.Init(new ForumsNewTopicNavigationArgs(
                      manga ? TopicType.Manga : TopicType.Anime,
                      string.IsNullOrWhiteSpace(MediaTitle) ? "this title" : Uri.UnescapeDataString(MediaTitle),
                      mediaId));
                  return;
              }

              int board = 0;
              int.TryParse(BoardId, out board);
              Vm.Init(new ForumsNewTopicNavigationArgs((ForumBoards)board));
          }
          catch (Exception ex)
          {
              AppLog.Warn("ForumNewTopic", "MALPLUS ForumNewTopicPage Init failed: " + ex.Message);
          }
      }

      protected override void OnDisappearing()
      {
          base.OnDisappearing();
          Vm.UpdatePreview -= OnUpdatePreview;
      }

    // BBCode helpers mirror the reply overlay in ForumsTopicPage, operating
    // on this page's message editor instead.
    private void OnFormatBBCodeTapped(object sender, EventArgs e)
    {
        var tag = (sender as Button)?.CommandParameter as string;
        if (string.IsNullOrWhiteSpace(tag) || MessageEditor == null)
            return;

        var text = MessageEditor.Text ?? string.Empty;
        var start = Math.Max(0, Math.Min(MessageEditor.CursorPosition, text.Length));
        var length = Math.Max(0, Math.Min(MessageEditor.SelectionLength, text.Length - start));
        var openTag = $"[{tag}]";
        var closeTag = $"[/{tag}]";
        if (length > 0)
        {
            var selected = text.Substring(start, length);
            text = text.Remove(start, length).Insert(start, openTag + selected + closeTag);
            MessageEditor.Text = text;
            MessageEditor.CursorPosition = start + openTag.Length + selected.Length + closeTag.Length;
        }
        else
        {
            text = text.Insert(start, openTag + closeTag);
            MessageEditor.Text = text;
            MessageEditor.CursorPosition = start + openTag.Length;
        }
    }

    private async void OnInsertUrlTapped(object sender, EventArgs e)
    {
        var url = await DisplayPromptAsync("URL", "Enter the URL", keyboard: Keyboard.Url);
        if (string.IsNullOrWhiteSpace(url))
            return;
        var start = Math.Max(0, Math.Min(MessageEditor.CursorPosition, MessageEditor.Text?.Length ?? 0));
        var length = Math.Max(0, Math.Min(MessageEditor.SelectionLength, (MessageEditor.Text?.Length ?? 0) - start));
        var text = MessageEditor.Text ?? string.Empty;
        string replacement;
        if (length > 0)
        {
            var selected = text.Substring(start, length);
            replacement = $"[url={url}]{selected}[/url]";
            text = text.Remove(start, length).Insert(start, replacement);
        }
        else
        {
            replacement = $"[url={url}]Text[/url]";
            text = text.Insert(start, replacement);
        }
        MessageEditor.Text = text;
        MessageEditor.CursorPosition = start + replacement.Length;
    }

    private async void OnInsertImageTapped(object sender, EventArgs e)
    {
        var url = await DisplayPromptAsync("Image", "Enter image URL", keyboard: Keyboard.Url);
        if (string.IsNullOrWhiteSpace(url))
            return;
        InsertAtCursor($"[img]{url}[/img]");
    }

    private async void OnInsertQuoteTapped(object sender, EventArgs e)
    {
        var name = await DisplayPromptAsync("Quote", "Quote author (optional)", accept: "OK", cancel: "Cancel");
        var start = Math.Max(0, Math.Min(MessageEditor.CursorPosition, MessageEditor.Text?.Length ?? 0));
        var length = Math.Max(0, Math.Min(MessageEditor.SelectionLength, (MessageEditor.Text?.Length ?? 0) - start));
        var text = MessageEditor.Text ?? string.Empty;
        string replacement;
        if (length > 0)
        {
            var selected = text.Substring(start, length);
            replacement = $"[quote={name} message=0]{selected}[/quote]";
            text = text.Remove(start, length).Insert(start, replacement);
        }
        else
        {
            replacement = $"[quote={name} message=0]Text[/quote]";
            text = text.Insert(start, replacement);
        }
        MessageEditor.Text = text;
        MessageEditor.CursorPosition = start + replacement.Length;
    }

    private void OnInsertListTapped(object sender, EventArgs e)
    {
        InsertAtCursor("[list]\n[*]Item\n[/list]");
    }

    private async void OnInsertColorTapped(object sender, EventArgs e)
    {
        var color = await DisplayPromptAsync("Color", "Enter color (red/blue/#00FF00)", accept: "OK", cancel: "Cancel");
        if (string.IsNullOrWhiteSpace(color))
            return;
        var start = Math.Max(0, Math.Min(MessageEditor.CursorPosition, MessageEditor.Text?.Length ?? 0));
        var length = Math.Max(0, Math.Min(MessageEditor.SelectionLength, (MessageEditor.Text?.Length ?? 0) - start));
        var text = MessageEditor.Text ?? string.Empty;
        if (length > 0)
        {
            var selected = text.Substring(start, length);
            text = text.Remove(start, length).Insert(start, $"[color={color}]{selected}[/color]");
            MessageEditor.Text = text;
            MessageEditor.CursorPosition = start + selected.Length + $"[color={color}]".Length + 8;
        }
        else
        {
            var replacement = $"[color={color}][/color]";
            text = text.Insert(start, replacement);
            MessageEditor.Text = text;
            MessageEditor.CursorPosition = start + replacement.Length - 9;
        }
    }

    private void InsertAtCursor(string content)
    {
        if (MessageEditor == null)
            return;
        var text = MessageEditor.Text ?? string.Empty;
        var start = Math.Max(0, Math.Min(MessageEditor.CursorPosition, text.Length));
        text = text.Insert(start, content);
        MessageEditor.Text = text;
        MessageEditor.CursorPosition = start + content.Length;
    }
}

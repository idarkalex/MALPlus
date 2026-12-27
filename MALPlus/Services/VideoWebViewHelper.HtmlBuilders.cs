using System.Net;
using System.Text.RegularExpressions;
using Android.Webkit;

namespace MALPlus.Services;

public static partial class VideoWebViewHelper
{
    /// <summary>
    ///     When a theme was last asked for, used to spot one opened right after another.
    /// </summary>
    private static DateTime _lastRequestedUtc = DateTime.MinValue;

    /// <summary>
    ///     Smallest gap between two themes when they are being flipped through back to back.
    /// </summary>
    /// <remarks>
    ///     The origin lets a handful of requests through per IP and then refuses the rest until it
    ///     refills. Tapping down a list of themes spends them in a burst, because each one is a fresh
    ///     transfer on top of the one still being torn down, and the player is asking again before the
    ///     previous abort has finished landing.
    /// </remarks>
    private static readonly TimeSpan BurstGap = TimeSpan.FromMilliseconds(700);

    /// <summary>
    ///     The window in which a new theme counts as part of the same burst.
    /// </summary>
    /// <remarks>
    ///     Deliberately short, so the wait only ever applies to someone who is actually flipping. Anyone
    ///     who stops to watch, or who comes back minutes later, is never delayed by this.
    /// </remarks>
    private static readonly TimeSpan BurstWindow = TimeSpan.FromMilliseconds(900);

    /// <summary>
    ///     How long the caller must wait before asking for this theme, zero when it can go now.
    /// </summary>
    /// <remarks>
    ///     Not a fixed delay on every video: a single theme opened from a cold page must start at once,
    ///     and a delay there would be a delay on every entry into the app. This only returns a wait when
    ///     the previous theme was requested within <see cref="BurstWindow"/>, which is the case where
    ///     the origin is actually refusing.
    /// </remarks>
    public static TimeSpan BurstDelay()
    {
        var now = DateTime.UtcNow;
        var since = now - _lastRequestedUtc;
        _lastRequestedUtc = now;
        if (since > BurstWindow)
            return TimeSpan.Zero;
        var remaining = BurstGap - since;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>
    ///     Forgets the last request, so the next theme is never delayed by something from a previous
    ///     page or a previous minute.
    /// </summary>
    public static void ResetBurst() => _lastRequestedUtc = DateTime.MinValue;

    public static string ExtractYouTubeId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var match = Regex.Match(url, @"(?:vnd\.youtube:|v=|/embed/|youtu\.be/)([A-Za-z0-9_\-]{6,})");
            return match.Success ? match.Groups[1].Value : null;
        }
        catch { return null; }
    }

    private static bool IsSearchUrl(string url) =>
        !string.IsNullOrEmpty(url) && url.Contains("search_query=", StringComparison.OrdinalIgnoreCase);

    public static bool IsDirectMedia(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var lower = url.Split('?')[0].ToLowerInvariant();
        return lower.EndsWith(".webm") || lower.EndsWith(".mp4") || lower.EndsWith(".m4v")
               || lower.EndsWith(".ogg") || lower.EndsWith(".mp3") || lower.EndsWith(".m4a");
    }

    public static string ToEmbedUrl(string url, bool autoplay)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        try
        {
            var id = ExtractYouTubeId(url);
            if (!string.IsNullOrEmpty(id))
                return $"https://www.youtube.com/embed/{id}" + (autoplay ? "?autoplay=1" : "");
            return url;
        }
        catch { return url; }
    }

    /// <summary>
    /// Single entry point for every video overlay in the app. Returns the source to hand to
    /// a WebView, already routed to the right player (YouTube iframe or direct media element).
    /// </summary>
    public static HtmlWebViewSource BuildSource(string url, bool autoplay = true)
    {
        return new HtmlWebViewSource
        {
            Html = BuildPlayerHtml(url, autoplay),
            BaseUrl = PlaybackBaseUrl
        };
    }

    public static string BuildPlayerHtml(string url, bool autoplay = true)
    {
        if (string.IsNullOrWhiteSpace(url))
            return BuildPlayerShell("<p style='color:#d4e4f7;font-family:sans-serif;padding:24px'>No video</p>");

        if (IsDirectMedia(url))
            return BuildDirectMediaHtml(url, autoplay);

        if (IsSearchUrl(url))
        {
            // A search page is not a player and YouTube refuses to frame it (X-Frame-Options on
            // m.youtube.com), so this must navigate the WebView itself rather than embed results in
            // an iframe. Pages normally open this externally; this is only a safety net.
            var match = Regex.Match(url, @"search_query=([^&]+)");
            var results = match.Success
                ? "https://www.youtube.com/results?search_query=" + match.Groups[1].Value
                : url;
            return BuildPlayerShell(
                "<p style='color:#d4e4f7;font-family:sans-serif;padding:24px'>Opening YouTube search results...</p>" +
                "<script>window.location.replace('" + results.Replace("'", "%27") + "');</script>");
        }

        return BuildEmbedHtml(ToEmbedUrl(url, autoplay));
    }

    private static string SafeHttpUrlForHtmlAttr(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) ||
            !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)))
            return string.Empty;
        return System.Net.WebUtility.HtmlEncode(uri.AbsoluteUri);
    }

    public static string BuildEmbedHtml(string embedUrl)
    {
        if (!embedUrl.Contains("?")) embedUrl += "?enablejsapi=1&playsinline=1&origin=https%3A%2F%2Fmyanimelist.net";
        else embedUrl += "&enablejsapi=1&playsinline=1&origin=https%3A%2F%2Fmyanimelist.net";
        var safeUrl = SafeHttpUrlForHtmlAttr(embedUrl);
        return BuildPlayerShell(
            "<iframe src='" + safeUrl + "' referrerpolicy='strict-origin-when-cross-origin' allow='autoplay;encrypted-media;fullscreen' allowfullscreen></iframe>",
            "<script>window.addEventListener('message',function(e){try{var d=e.data||{};if(typeof d==='string'){console.log('YTRAW '+d);}else if(d.event){console.log('YTEVT '+d.event+(d.info?JSON.stringify(d.info):''));}}catch(x){}});</script>");
    }

    /// <summary>
    ///     A direct media file, played by Chromium's own controls.
    /// </summary>
    /// <remarks>
    ///     This used to ship a hand written transport: a four pixel bar with no thumb, and a single
    ///     onclick to seek. That is why the player looked broken and was replaced by ExoPlayer — a touch
    ///     drag on a four pixel target either did nothing or jumped somewhere arbitrary, and the duration
    ///     read 0:00 until the metadata arrived because it was only written once v.duration existed.
    ///     <para>
    ///     None of that was a limit of the WebView. Native controls give the real thing: a seek bar with
    ///     a thumb that drags under the finger, the duration, volume and fullscreen, all handled by the
    ///     same engine that decodes the file. So this is now one element and no script, where before it
    ///     was an element plus two dozen lines that reimplemented it badly.
    ///     </para>
    /// </remarks>
    private static string BuildDirectMediaHtml(string url, bool autoplay)
    {
        var autoplayAttr = autoplay ? " autoplay" : "";
        var safeUrl = SafeHttpUrlForHtmlAttr(url);
        return BuildPlayerShell(
            "<div id='splash'></div>" +
            "<div id='stage'><video id='video' src='" + safeUrl + "'" + autoplayAttr +
            " playsinline controls preload='auto'></video></div>",
            "<script>" +
            "var v=document.getElementById('video'),splash=document.getElementById('splash');" +
            "v.addEventListener('dblclick',function(e){e.preventDefault();if(document.fullscreenElement||document.webkitFullscreenElement){if(document.exitFullscreen)document.exitFullscreen();else if(document.webkitExitFullscreen)document.webkitExitFullscreen();}else{if(v.requestFullscreen)v.requestFullscreen();else if(v.webkitRequestFullscreen)v.webkitRequestFullscreen();}});" +
            "v.onplaying=function(){splash.style.opacity='0';};" +
            // Watchdog. The element's own error event is not enough: the origin refuses with a 503 and
            // an empty body, which Chromium does not always surface as an error on the element, so the
            // page sat on the splash with the app never told. If it has not started playing by now,
            // report it as failed so the app can ask again. A slow connection could trip this, which is
            // why the wait is generous and why a successful play cancels it.
            "var started=false,timer=setTimeout(function(){" +
            "if(!started){splash.style.opacity='0';console.log('ATVIDEO:e|'+v.currentSrc);}},8000);" +
            "v.addEventListener('playing',function(){started=true;clearTimeout(timer);},{once:true});" +
            "v.addEventListener('loadeddata',function(){started=true;clearTimeout(timer);},{once:true});" +
            // Chromium refuses to start a media element from an attribute alone when the document was
            // not opened by a gesture, and a rejected play() leaves the black splash up over the player
            // for good. Retrying gets it going without the reader having to tap twice.
            "function kick(){var p=v.play();if(p&&p.catch){p.catch(function(e){console.log('play-rejected '+e.name);setTimeout(function(){v.play().catch(function(){});},900);});}}" +
            "v.addEventListener('canplay',function(){kick();},{once:true});" +
            "v.addEventListener('loadedmetadata',function(){kick();},{once:true});" +
            // The element error still reports too, for when Chromium does raise it.
            "v.addEventListener('error',function(){splash.style.opacity='0';console.error('video-error code='+(v.error?v.error.code:-1)+' net='+v.networkState);" +
            "console.log('ATVIDEO:e|'+v.currentSrc);});" +
            "v.addEventListener('playing',function(){" +
            "console.log('ATVIDEO:o|'+v.currentSrc);},{once:true});" +
            "kick();" +
            // The splash is removed on a timer as well as on playback, so a file that never starts shows
            // the native controls over black rather than an unexplained black rectangle.
            "setTimeout(function(){splash.style.opacity='0';},6000);" +
            "</script>",
            directMedia: true);
    }

    /// <summary>Resolution spinner shown while we look for the OP/ED source.</summary>
    public static string BuildLoadingHtml()
    {
        return "<html><head><meta name='viewport' content='width=device-width,initial-scale=1'/><meta name='color-scheme' content='dark'/><style>" +
               "@keyframes spin{to{transform:rotate(360deg)}}" +
               "html,body{margin:0;padding:0;background:#000;height:100%;overflow:hidden}" +
               "#s{position:absolute;top:50%;left:50%;width:44px;height:44px;margin:-22px 0 0 -22px;" +
               $"border:4px solid rgba(255,255,255,0.2);border-top-color:{ThemeService.CurrentAccent.ToArgbHex()};border-radius:50%;animation:spin 1s linear infinite}}" +
               "</style></head><body><div id='s'></div></body></html>";
    }

    private static double StatusBarTopDp()
    {
#if ANDROID
        try
        {
            var density = Math.Max(1, Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density);
            return WindowInsetsHelper.Insets().Top / density;
        }
        catch { return 0; }
#else
        return 0;
#endif
    }

    private static string BuildPlayerShell(string body, string script = null, bool directMedia = false)
    {
        var videoStyle = directMedia
            // The stage fills the container and the element fills the stage. It used to stop 56px short
            // of the bottom "so Chromium's own control bar sits on its own strip", but the native
            // controls draw over the <video> element itself and never used that strip; with it, the
            // element was also sized by the file's intrinsic size (width/height auto, capped by
            // max-width/max-height), so a direct-media file rendered letterboxed with black down each
            // side instead of filling the box. object-fit:contain keeps the picture undistorted, so the
            // only letterboxing left is the unavoidable top/bottom one when the box is not the video's
            // aspect. The iframe branch below was already width/height 100% all along, which is why a
            // YouTube-sourced theme filled the box and an AnimeThemes one did not.
            ? "#stage{position:absolute;top:0;left:0;right:0;bottom:0;display:flex;align-items:center;justify-content:center;background:#000}" +
              "#video{width:100%;height:100%;max-width:100%;max-height:100%;object-fit:contain;background:#000}" +
              "#splash{position:absolute;top:0;left:0;width:100%;height:100%;background:#000;z-index:20;transition:opacity 0.3s;pointer-events:none}"
            : "iframe{position:absolute;top:" + StatusBarTopDp().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "px;left:0;width:100%;height:calc(100% - " + StatusBarTopDp().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "px);border:none;background:#000}";

        var wheelBridge =
            "<script>(function(){try{if(window.chrome&&window.chrome.webview){" +
            "window.addEventListener('wheel',function(e){try{window.chrome.webview.postMessage('WHEEL:'+Math.round(e.deltaY));}catch(err){}},{passive:true});" +
            "var _lastMove=0;document.addEventListener('mousemove',function(){var now=Date.now();if(now-_lastMove>160){_lastMove=now;try{window.chrome.webview.postMessage('MOUSEMOVE');}catch(err){}}},{passive:true});" +
            "}}catch(err){}})();</script>";

        return "<html><head><meta name='viewport' content='width=device-width,initial-scale=1'/><meta name='color-scheme' content='dark'/>" +
               "<style>*{box-sizing:border-box}" +
               "html,body{margin:0;padding:0;height:100%;background:#000;overflow:hidden;font-family:sans-serif;user-select:none}" +
               videoStyle + "</style></head><body>" + body +
               wheelBridge +
               (string.IsNullOrEmpty(script) ? "" : script) +
               "</body></html>";
    }

    /// <summary>
    /// Scrapes the first video id out of a YouTube search results page. Used as the
    /// secondary source when AnimeThemes has no usable match.
    /// </summary>
    /// <summary>Debug-only: forces the search scrape to miss so the external-search path can be tested.</summary>
    public static bool ForceSearchFailure;

    public static async Task<string> SearchYouTubeVideoId(string query)
    {
        if (ForceSearchFailure) return null;
        if (string.IsNullOrWhiteSpace(query)) return null;

        var variants = new System.Collections.Generic.List<string> { query.Trim() };
        var stripped = Regex.Replace(
            query.Trim(), @"\s+(?:OP|ED)\s*\d+\s*$", "", RegexOptions.IgnoreCase).Trim();
        if (stripped.Length > 0 &&
            !string.Equals(stripped, variants[0], StringComparison.OrdinalIgnoreCase))
        {
            variants.Add(stripped);
        }

        foreach (var variant in variants)
        {
            var encoded = System.Net.WebUtility.UrlEncode(variant);
            var urls = new[]
            {
                "https://www.youtube.com/results?search_query=" + encoded + "&hl=en&gl=US",
                "https://m.youtube.com/results?search_query=" + encoded + "&hl=en&gl=US"
            };

            foreach (var url in urls)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);
                    request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
                    // EU consent wall: without this YouTube answers a consent page with no video ids.
                    request.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+cb.1501384868; SOCS=CAI");
                    using var response = await SearchClient.SendAsync(request, cts.Token);
                    if (!response.IsSuccessStatusCode)
                        continue;
                    var html = await response.Content.ReadAsStringAsync(cts.Token);
                    if (string.IsNullOrEmpty(html)) continue;
                    var verified = MALPlus.XShared.Utils.YouTubeSearchScraper.ExtractVerifiedVideoId(html, variant);
                    if (!string.IsNullOrEmpty(verified))
                        return verified;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("MALPlus Video", "YouTube search failed: " + ex.GetType().Name);
                }
            }
        }
        return null;
    }
}

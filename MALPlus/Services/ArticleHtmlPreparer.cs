using System;
using System.Text.RegularExpressions;

namespace MALPlus.Services;

/// <summary>
///     Prepares the scraped article body for the reader WebView.
///
///     Two problems are fixed here, both of them caused by rendering third-party markup inside
///     our own page:
///     - YouTube's player refuses to boot from an embedding page it cannot identify, which is
///       the "error 153" the news articles showed for every trailer. The iframes are rewritten
///       to the same canonical embed the video overlay uses (enablejsapi/playsinline/origin).
///     - The article is served from our own origin on Windows, so any relative href or src
///       would resolve against the wrong host. They are turned into absolute URLs first.
/// </summary>
public static class ArticleHtmlPreparer
{
    private static readonly Regex IframeTagRx =
        new("<iframe\\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SrcAttributeRx =
        new("\\bsrc\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HrefAttributeRx =
        new("\\bhref\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex YouTubeIdRx =
        new("(?:vnd\\.youtube:|youtube-nocookie\\.com/(?:embed|v)/|youtube\\.com/(?:embed|v|watch)|youtu\\.be/)" +
            "(?:.*?[?&]v=)?([A-Za-z0-9_\\-]{6,})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Prepare(string html, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(html))
            return html ?? string.Empty;

        var prepared = FixYouTubeEmbeds(html);
        prepared = AbsolutizeUrls(prepared, baseUrl);
        return prepared;
    }

    private static bool IsYouTube(string url) =>
        !string.IsNullOrEmpty(url) &&
        (url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
         url.Contains("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
         url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase));

    public static string ExtractYouTubeId(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        try
        {
            var match = YouTubeIdRx.Match(url);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    ///     Rewrites every YouTube iframe to the embed URL, with the same query parameters the
    ///     overlay player uses. Without <c>origin</c> the player reports error 153 and never
    ///     starts, which is what the news reader was doing.
    /// </summary>
    private static string FixYouTubeEmbeds(string html)
    {
        try
        {
            return IframeTagRx.Replace(html, tag =>
            {
                var srcMatch = SrcAttributeRx.Match(tag.Value);
                if (!srcMatch.Success)
                    return tag.Value;

                var src = srcMatch.Groups[1].Value;
                if (!IsYouTube(src))
                    return tag.Value;

                var id = ExtractYouTubeId(src);
                if (string.IsNullOrEmpty(id))
                    return tag.Value;

                var embed = "https://www.youtube.com/embed/" + id +
                            "?enablejsapi=1&playsinline=1&rel=0&origin=" +
                            Uri.EscapeDataString("https://myanimelist.net");

                return tag.Value
                    .Remove(srcMatch.Index, srcMatch.Length)
                    .Insert(srcMatch.Index, "src=\"" + embed + "\"");
            });
        }
        catch (Exception)
        {
            return html;
        }
    }

    /// <summary>
    ///     Makes relative links and images absolute against the article they came from. Content
    ///     fetched from MAL needs myanimelist.net and content from ANN needs
    ///     animenewsnetwork.com, and once the document is served from a different host the
    ///     browser has no way to guess which.
    /// </summary>
    private static string AbsolutizeUrls(string html, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) ||
            !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
            return html;

        try
        {
            html = SrcAttributeRx.Replace(html, m => Rewrite(m, baseUri));
            html = HrefAttributeRx.Replace(html, m => Rewrite(m, baseUri));
            return html;
        }
        catch (Exception)
        {
            return html;
        }
    }

    private static string Rewrite(Match match, Uri baseUri)
    {
        var value = match.Groups[1].Value;
        if (string.IsNullOrWhiteSpace(value) ||
            value.StartsWith("#", StringComparison.Ordinal) ||
            value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            return match.Value;

        if (value.StartsWith("//", StringComparison.Ordinal))
            return Replace(match, "https:" + value);

        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return match.Value;

        try
        {
            return Replace(match, new Uri(baseUri, value).AbsoluteUri);
        }
        catch (Exception)
        {
            return match.Value;
        }
    }

    private static string Replace(Match match, string newValue) =>
        match.Value
            .Remove(match.Groups[1].Index - match.Index, match.Groups[1].Length)
            .Insert(match.Groups[1].Index - match.Index, newValue);
}

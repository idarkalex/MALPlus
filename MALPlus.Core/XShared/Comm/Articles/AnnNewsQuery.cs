using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Articles
{
    public class AnnNewsQuery : Query
    {
        private const string RssUrl = "https://www.animenewsnetwork.com/all/rss.xml?ann-edition=us";

        public AnnNewsQuery()
        {
            Request = new Uri(RssUrl);
        }

        public static Action<Action> UiDispatcher { get; set; }
        public static Func<string, Task> ImagePrewarmer { get; set; }

        private static void DispatchToUi(Action action)
        {
            if (action == null)
                return;
            var dispatcher = UiDispatcher;
            if (dispatcher != null)
                dispatcher(action);
            else
                action();
        }

        private static readonly System.Net.Http.HttpClient AnnClient = CreateAnnClient();

        private static System.Net.Http.HttpClient CreateAnnClient()
        {
            var handler = new System.Net.Http.HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip |
                                         DecompressionMethods.Deflate |
                                         DecompressionMethods.Brotli
            };
            var client = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
            return client;
        }

        public async Task<List<MalNewsUnitModel>> GetAnnNewsIndex(bool force = false)
        {
            var cached = force
                ? null
                : await DataCache.RetrieveData<List<MalNewsUnitModel>>("ann_news_index_v9.json", "Articles", 1);
            if (cached != null && cached.Count > 0)
            {
                await ApplyRememberedThumbs(cached);
                _ = PrefetchThumbs(cached);
                return cached;
            }

            // Fetch RSS XML and news page thumbnails in parallel to cut loading latency in half
            var rssTask = FetchRssAsync();
            var thumbsTask = FetchThumbMap();
            await Task.WhenAll(rssTask, thumbsTask);

            var raw = await rssTask;
            if (string.IsNullOrEmpty(raw))
            {
                // ANN is behind a Cloudflare challenge from this network right now: serve the
                // expired index instead of a blank tab.
                return await RetrieveStaleIndexAsync() ?? new List<MalNewsUnitModel>();
            }

            var output = ParseRss(raw);
            if (output.Count > 0)
            {
                var thumbs = await thumbsTask;
                var filled = 0;
                foreach (var entry in output)
                {
                    if (string.IsNullOrEmpty(entry.ImgUrl) && thumbs.TryGetValue(entry.Id, out var thumb))
                    {
                        entry.ImgUrl = thumb;
                        filled++;
                    }
                }
                await ApplyRememberedThumbs(output);
                await DataCache.SaveData(output, "ann_news_index_v9.json", "Articles");
                _ = PrefetchThumbs(output);
            }
            return output.Count > 0 ? output : await RetrieveStaleIndexAsync() ?? output;
        }

        private static async Task<List<MalNewsUnitModel>> RetrieveStaleIndexAsync()
        {
            try
            {
                var stale = await DataCache.RetrieveData<List<MalNewsUnitModel>>("ann_news_index_v9.json", "Articles", 0);
                if (stale != null && stale.Count > 0)
                {
                    CoreLog.Warn("AnnNews", "RSS fetch failed; serving stale cached index");
                    await ApplyRememberedThumbs(stale);
                    _ = PrefetchThumbs(stale);
                    return stale;
                }
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnnNews", "stale cache read failed: " + ex.GetType().Name);
            }
            return null;
        }

        private static async Task<string> FetchRssAsync()
        {
            Exception lastError = null;
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var raw = await AnnClient.GetStringAsync(RssUrl);
                    if (!string.IsNullOrWhiteSpace(raw))
                        return raw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    if (attempt < 3)
                        await Task.Delay(TimeSpan.FromSeconds(attempt));
                }
            }
            CoreLog.Warn("AnnNews", $"RSS fetch failed after 3 attempts: {lastError?.GetType().Name}");
            return null;
        }

        public static async Task<string> GetAnnArticleHtml(string url, string id)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var requestUri) ||
                (requestUri.Scheme != Uri.UriSchemeHttp && requestUri.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }

            var cached = await DataCache.RetrieveArticleContentData($"ann_v5_{id}", MalNewsType.News);
            if (cached != null)
            {
                // Also on the cached path: the card only needs a cheap regex over the body we
                // already have, and doing it here means a story opened once keeps its picture
                // even when its body is never downloaded again.
                RememberArticleThumb(id, cached);
                return cached;
            }

            string html = null;
            for (var attempt = 1; attempt <= 3 && html == null; attempt++)
            {
                try
                {
                    using (var request = new System.Net.Http.HttpRequestMessage(
                        System.Net.Http.HttpMethod.Get, requestUri))
                    {
                        request.Headers.Add("User-Agent",
                            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                        using (var response = await AnnClient.SendAsync(request))
                        {
                            if (response.IsSuccessStatusCode)
                                html = await response.Content.ReadAsStringAsync();
                        }
                    }
                    if (html == null && attempt < 3)
                        await Task.Delay(TimeSpan.FromSeconds(attempt));
                }
                catch (Exception)
                {
                    if (attempt < 3)
                        await Task.Delay(TimeSpan.FromSeconds(attempt));
                }
            }
            if (string.IsNullOrEmpty(html))
                return null;

            try
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                var body = doc.DocumentNode.Descendants("div")
                    .FirstOrDefault(node => node.Attributes["class"]?.Value?.Contains("KonaBody") ?? false);
                if (body == null)
                    body = doc.DocumentNode.SelectSingleNode("//*[@itemprop='articleBody']");
                if (body == null)
                    body = doc.DocumentNode.Descendants("div")
                        .FirstOrDefault(node => node.Attributes["class"]?.Value?.Contains("text-zone") ?? false);
                if (body == null)
                    body = doc.DocumentNode.SelectSingleNode("//article")
                        ?? doc.DocumentNode.SelectSingleNode("//main");
                if (body == null)
                    body = doc.DocumentNode.SelectSingleNode("//body");
                if (body == null)
                    return null;

                foreach (var script in body.Descendants("script").ToList())
                    script.Remove();
                foreach (var style in body.Descendants("style").ToList())
                    style.Remove();

                // Normalize images: absolute https src, no lazy attrs, no srcset overflow
                var imgCount = 0;
                foreach (var img in body.Descendants("img").ToList())
                {
                    imgCount++;
                    var srcAttr = img.Attributes["src"];
                    var src = srcAttr?.Value ?? "";
                    if (string.IsNullOrEmpty(src))
                    {
                        var lazy = img.Attributes["data-src"]?.Value ?? img.Attributes["data-lazy-src"]?.Value;
                        if (string.IsNullOrEmpty(lazy))
                        {
                            // <picture><source srcset="..."> pattern: fall back to first srcset URL
                            var picture = img.ParentNode != null && img.ParentNode.Name == "picture"
                                ? img.ParentNode.SelectSingleNode("source[@srcset]")
                                : null;
                            if (picture != null)
                                lazy = picture.Attributes["srcset"]?.Value?.Split(',')[0]?.Trim().Split(' ')[0];
                        }
                        if (!string.IsNullOrEmpty(lazy))
                        {
                            src = lazy;
                            img.SetAttributeValue("src", src);
                        }
                    }
                    if (src.StartsWith("//"))
                    {
                        src = "https:" + src;
                        img.SetAttributeValue("src", src);
                    }
                    else if (!string.IsNullOrEmpty(src) && !src.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            img.SetAttributeValue("src", new Uri(requestUri, src).AbsoluteUri);
                        }
                        catch
                        {
                        }
                    }
                    foreach (var attr in img.Attributes.Where(a =>
                                 a.Name == "srcset" || a.Name == "sizes" || a.Name.StartsWith("data-")).ToList())
                        attr.Remove();
                    var finalSrc = img.Attributes["src"]?.Value ?? "";
                    var isPlaceholder = string.IsNullOrEmpty(finalSrc) || finalSrc.Contains("data:image") ||
                        Regex.IsMatch(finalSrc, @"(spacer|1x1|blank|pixel|lazy)", RegexOptions.IgnoreCase);
                    if (isPlaceholder)
                    {
                        img.Remove();
                        continue;
                    }
                    // Broken images must not leave giant empty blocks in the reader
                    img.SetAttributeValue("onerror", "this.style.display='none'");
                    img.SetAttributeValue("style", "max-width:100%;height:auto;");
                    // Lazy loading defers anything below the fold, which inside the reader read as
                    // "the pictures never load". The body is already small; load them eagerly.
                    img.Attributes.Remove("loading");
                }

                // ANN keeps the hero image outside the body container: pull og:image
                var og = Regex.Match(html, "property=\"og:image\"[^>]*content=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                if (!og.Success)
                    og = Regex.Match(html, "content=\"([^\"]+)\"[^>]*property=\"og:image\"", RegexOptions.IgnoreCase);
                var inner = body.InnerHtml;
                if (og.Success)
                {
                    var ogUrl = SanitizeUrl(og.Groups[1].Value);
                    // Only real content images; ANN's generic logos live elsewhere
                    var isContent = ogUrl.Contains("/cms/") || ogUrl.Contains("/thumbnails/");
                    if (isContent && !string.IsNullOrEmpty(ogUrl) && !inner.Contains(ogUrl))
                        inner = "<img src=\"" + ogUrl + "\" style=\"max-width:100%;height:auto;\" />" + inner;
                }

                DataCache.SaveArticleContentData($"ann_v5_{id}", inner, MalNewsType.News);
                RememberArticleThumb(id, inner);
                return inner;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        ///     The RSS carries no images at all, and only a couple of the stories on the news index
        ///     have a thumbnail there, so most cards had no picture even though every story has
        ///     one. The article itself is the only place left to get it from.
        ///     Budget is deliberately small and results are remembered per id, so each story is
        ///     fetched at most once and never again. Only the top of the list is worth it: that is
        ///     what the user can see.
        /// </summary>
        private const int AnnThumbPrefetchCount = 18;

        /// <summary>
        ///     Cheap part: only reads what earlier visits already learned. Awaited, because it is
        ///     a handful of local reads and it fills most of the list.
        /// </summary>
        private static async Task ApplyRememberedThumbs(List<MalNewsUnitModel> entries)
        {
            if (entries == null)
                return;
            foreach (var entry in entries)
            {
                // The date is derived rather than stored, so an index cached before the card
                // started showing it fills itself in without a rebuild.
                if (string.IsNullOrEmpty(entry.PublishedLabel) && entry.PublishedAt.HasValue)
                    entry.PublishedLabel = entry.PublishedAt.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(entry.ImgUrl) || string.IsNullOrEmpty(entry.Id))
                    continue;
                var remembered = await RecallArticleThumb(entry.Id);
                if (!string.IsNullOrEmpty(remembered))
                    DispatchToUi(() => entry.ImgUrl = remembered);
            }
        }

        /// <summary>
        ///     Runs after the list is already on screen. Fetching a dozen story pages takes
        ///     several seconds and blocking the tab on it cost a visible five second wait, so the
        ///     cards start blank and fill themselves in as each answer lands.
        /// </summary>
        private static async Task PrefetchThumbs(List<MalNewsUnitModel> entries)
        {
            if (entries == null || entries.Count == 0)
                return;

            // Warm already-known thumbnails first in parallel so visible cards appear immediately on Windows
            // instead of queueing behind slow HTML article fetches.
            if (ImagePrewarmer != null)
            {
                var knownTasks = new List<Task>();
                foreach (var entry in entries)
                {
                    if (string.IsNullOrEmpty(entry.ImgUrl))
                        continue;
                    if (knownTasks.Count >= AnnThumbPrefetchCount)
                        break;
                    var captured = entry;
                    knownTasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            await ImagePrewarmer(captured.ImgUrl).ConfigureAwait(false);
                            DispatchToUi(() => captured.NotifyImgRefreshed());
                        }
                        catch
                        {
                        }
                    }));
                }
                if (knownTasks.Count > 0)
                    await Task.WhenAll(knownTasks).ConfigureAwait(false);
            }

            var pending = 0;
            var failures = 0;
            foreach (var entry in entries)
            {
                if (!string.IsNullOrEmpty(entry.ImgUrl))
                    continue;
                if (string.IsNullOrEmpty(entry.Id))
                    continue;
                // The budget covers several screens. It used to stop at the twelfth story, which
                // read as "images stop here" rather than as a limit, so the placeholders and the
                // remembered per id results carry the rest.
                if (pending >= AnnThumbPrefetchCount || failures >= 6)
                    break;
                pending++;

                var remembered = await RecallArticleThumb(entry.Id);
                if (!string.IsNullOrEmpty(remembered))
                {
                    if (ImagePrewarmer != null)
                    {
                        try { await ImagePrewarmer(remembered); } catch { }
                    }
                    DispatchToUi(() => entry.ImgUrl = remembered);
                    continue;
                }
                if (string.IsNullOrEmpty(entry.Url))
                    continue;
                try
                {
                    // Also fills the article cache, so opening the story later is instant.
                    var html = await GetAnnArticleHtml(entry.Url, entry.Id);
                    if (string.IsNullOrEmpty(html))
                    {
                        failures++;
                        continue;
                    }
                    var first = Regex.Match(html, "<img[^>]+src=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (!first.Success)
                        continue;
                    var url = SanitizeUrl(first.Groups[1].Value);
                    if (string.IsNullOrEmpty(url))
                        continue;
                    _ = DataCache.SaveData(url, AnnThumbFile(entry.Id), "Articles");
                    if (ImagePrewarmer != null)
                    {
                        try { await ImagePrewarmer(url); } catch { }
                    }
                    DispatchToUi(() => entry.ImgUrl = url);
                    failures = 0;
                }
                catch (Exception)
                {
                    failures++;
                }
                // Sequential on purpose: a burst of requests at ANN is what gets the whole feed
                // rate limited, and this shares the connection with the rest of the app.
                await Task.Delay(150);
            }
            try
            {
                await DataCache.SaveData(entries, "ann_news_index_v9.json", "Articles");
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        ///     Plenty of ANN stories have no thumbnail on the news index, so their card showed no
        ///     picture at all, even though the story itself always has one. The body is already
        ///     downloaded by the time we get here, so the first content image is remembered under
        ///     the story id and the index picks it up as a fallback. Costs no extra request.
        /// </summary>
        private static void RememberArticleThumb(string id, string articleHtml)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrEmpty(articleHtml))
                return;
            var match = Regex.Match(articleHtml, "<img[^>]+src=\"([^\"]+)\"", RegexOptions.IgnoreCase);
            if (!match.Success)
                return;
            var url = SanitizeUrl(match.Groups[1].Value);
            if (string.IsNullOrEmpty(url))
                return;
            try
            {
                _ = DataCache.SaveData(url, AnnThumbFile(id), "Articles");
            }
            catch (Exception)
            {
            }
        }

        private static string AnnThumbFile(string id) => $"ann_thumb_{id}.json";

        private static async Task<string> RecallArticleThumb(string id)
        {
            try
            {
                return await DataCache.RetrieveData<string>(AnnThumbFile(id), "Articles", -1);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string SanitizeUrl(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return "";
            var lastGt = raw.LastIndexOf('>');
            if (lastGt >= 0 && lastGt < raw.Length - 1)
                raw = raw.Substring(lastGt + 1);
            var match = Regex.Match(raw, @"https?://[^\s<>""']+", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                // The listing serves relative sources ("/thumbnails/..."): without
                // resolving them against ANN every entry was dropped and the list
                // rendered without images.
                var relative = raw.Trim();
                if (relative.StartsWith("/"))
                    return "https://www.animenewsnetwork.com" + relative;
                return "";
            }
            var url = match.Value;
            if (url.StartsWith("//"))
                url = "https:" + url;
            return url;
        }

        /// <summary>
        /// ANN feeds carry no images; scrape the /news/ listing once and map
        /// article id -> thumbnail (data-src="/thumbnails/.../{id}/x.jpg").
        /// </summary>
public static async Task<Dictionary<string, string>> FetchThumbMap()
        {
            try
            {
                using (var request = new System.Net.Http.HttpRequestMessage(
                    System.Net.Http.HttpMethod.Get, "https://www.animenewsnetwork.com/news/"))
                {
                    request.Headers.Add("User-Agent",
                        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                    using (var response = await AnnClient.SendAsync(request))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return new Dictionary<string, string>();
                        }
                        var html = await response.Content.ReadAsStringAsync();
                        var doc = new HtmlDocument();
                        doc.LoadHtml(html);
                        var map = new Dictionary<string, string>();
                        // Find all elements with data-src attribute (img or div)
                        foreach (var node in doc.DocumentNode.Descendants().Where(n => n.Attributes["data-src"] != null))
                        {
                            var dataSrc = node.Attributes["data-src"].Value;
                            var thumbUrl = SanitizeUrl(dataSrc);
                            if (string.IsNullOrEmpty(thumbUrl) || (!thumbUrl.Contains("/thumbnails/") && !thumbUrl.Contains("/images/cms/")))
                                continue;

                            string id = null;
                            // 1. Check parent herald container data-topics attribute (e.g. data-topics="article243810 news novels")
                            var topicsAttr = node.Ancestors().FirstOrDefault(a => a.Attributes["data-topics"] != null)?.Attributes["data-topics"]?.Value;
                            if (!string.IsNullOrEmpty(topicsAttr))
                            {
                                var m = Regex.Match(topicsAttr, @"article(\d+)");
                                if (m.Success)
                                    id = m.Groups[1].Value;
                            }

                            // 2. Check child or surrounding <a> link
                            if (string.IsNullOrEmpty(id))
                            {
                                var link = node.Descendants("a").Concat(node.Ancestors("a")).FirstOrDefault(a => a.Attributes["href"] != null);
                                if (link != null)
                                {
                                    var href = link.Attributes["href"].Value;
                                    var idMatch = Regex.Match(href, @"\.(\d+)(?:$|[?#])");
                                    if (idMatch.Success)
                                        id = idMatch.Groups[1].Value;
                                }
                            }

                            // 3. Extract article ID from image URL path (e.g. /news.10/243813/, /daily-briefs/243795/, etc.)
                            if (string.IsNullOrEmpty(id))
                            {
                                var match = Regex.Match(thumbUrl, @"/(?:news\.\d+|daily-briefs|herald/\d+|cms/\w+)/(\d+)/");
                                if (match.Success)
                                    id = match.Groups[1].Value;
                                else
                                {
                                    var digitMatch = Regex.Match(thumbUrl, @"/(\d{5,7})/");
                                    if (digitMatch.Success)
                                        id = digitMatch.Groups[1].Value;
                                }
                            }

                            if (!string.IsNullOrEmpty(id) && !map.ContainsKey(id))
                                map[id] = thumbUrl;
                        }
                        return map;
                    }
                }
            }
            catch (Exception)
            {
                return new Dictionary<string, string>();
            }
        }

        private static List<MalNewsUnitModel> ParseRss(string rss)
        {
            var output = new List<MalNewsUnitModel>();
            var items = Regex.Matches(rss, "<item>(?s)(.*?)</item>");
            foreach (Match item in items)
            {
                try
                {
                    var block = item.Groups[1].Value;
                    var title = StripHtml(WebUtility.HtmlDecode(ExtractTag(block, "title"))).Trim().TrimStart('>').Trim();
                    var link = SanitizeUrl(ExtractTag(block, "link"));
                    var rawDescription = ExtractRawTag(block, "description");
                    var description = StripHtml(WebUtility.HtmlDecode(rawDescription)).Trim().TrimStart('>').Trim();
                    var pubDate = ExtractTag(block, "pubDate");
                    var categories = new List<string>();
                    foreach (Match catMatch in Regex.Matches(block, "<category>(.*?)</category>"))
                        categories.Add(WebUtility.HtmlDecode(catMatch.Groups[1].Value.Trim()));
                    // Only content relevant to the app: anime and manga
                    var relevant = categories.Any(c =>
                        c.Equals("Anime", StringComparison.OrdinalIgnoreCase) ||
                        c.Equals("Manga", StringComparison.OrdinalIgnoreCase));
                    if (!relevant)
                        continue;
                    var category = string.Join(", ", categories.Where(c => !string.IsNullOrEmpty(c)));
                    var guid = ExtractTag(block, "guid");

                    if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(link))
                        continue;

                    DateTime? published = null;
                    if (!string.IsNullOrEmpty(pubDate) &&
                        DateTimeOffset.TryParse(pubDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
                        published = dto.UtcDateTime;

                    var imgUrl = ExtractFirstImage(rawDescription) ?? "";

                    output.Add(new MalNewsUnitModel
                    {
                        Title = title,
                        Url = link,
                        Highlight = description,
                        Tags = string.IsNullOrEmpty(category) ? "News" : category,
                        Author = "ANN",
                        Views = "",
                        Type = MalNewsType.News,
                        Source = "ANN",
                        PublishedAt = published,
                        PublishedLabel = published?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "",
                        ImgUrl = imgUrl,
                        Id = ExtractAnnId(link) ?? ExtractAnnId(guid) ?? Guid.NewGuid().ToString("N"),
                    });
                }
                catch (Exception)
                {
                }
            }

            var withImages = output.Count(o => !string.IsNullOrEmpty(o.ImgUrl));
            return output;
        }

        private static string ExtractTag(string block, string tag)
        {
            var match = Regex.Match(block, $"<{tag}(?s)(.*?)</{tag}>|<{tag}[^>]*>([^<]*)");
            if (!match.Success)
                return "";
            var value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            value = Regex.Replace(value, "^\\s*<!\\[CDATA\\[", "");
            value = Regex.Replace(value, "\\]\\]>\\s*$", "");
            // The first alternative swallows the ">" that closes the opening tag, so every
            // extracted value started with one. The title and the description had a
            // TrimStart('>') to cope with it, but the date did not, so it never parsed and the
            // card had no publication date at all.
            value = value.TrimStart('>', '<', ' ', '\t', '\r', '\n').Trim();
            return value;
        }

        private static string ExtractRawTag(string block, string tag)
        {
            var match = Regex.Match(block, $"<{tag}(?s)(.*?)</{tag}>");
            if (!match.Success)
                return "";
            return match.Groups[1].Value.Trim();
        }

        private static string ExtractFirstImage(string html)
        {
            if (string.IsNullOrEmpty(html))
                return null;
            var match = Regex.Match(html, "<img[^>]+(?:src|data-src)=[\"']([^\"']+)\"");
            if (!match.Success)
            {
                // Try data-src without src
                match = Regex.Match(html, "data-src=[\"']([^\"']+)\"");
            }
            if (!match.Success)
                return null;
            var src = WebUtility.HtmlDecode(match.Groups[1].Value);
            if (src.StartsWith("//"))
                src = "https:" + src;
            return src;
        }

        private static string StripHtml(string input) =>
            string.IsNullOrEmpty(input) ? input : Regex.Replace(input, "<.*?>", "").Trim();

        private static string ExtractAnnId(string url)
        {
            if (string.IsNullOrEmpty(url))
                return null;
            // ANN article URLs end with /.{id} (e.g. /news/.../.241011)
            // Capture digits after the final dot at end of path
            var match = Regex.Match(url, @"\.(\d+)(?=/|$|\.html|\?)");
            return match.Success ? match.Groups[1].Value : null;
        }
    }
}





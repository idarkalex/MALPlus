using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Models.ApiResponses;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Profile
{
    /// <summary>
    /// Searches MyAnimeList users via <c>myanimelist.net/users.php?q=...</c> (Desktop UA via
    /// <see cref="Query" />) plus direct profile resolution when the query matches a valid
    /// username, falling back to <c>prefix.json?type=user</c> if needed.
    /// </summary>
    public class UserSearchQuery : Query
    {
        private static readonly Regex UsernamePattern = new(@"^[A-Za-z0-9_-]{2,16}$", RegexOptions.Compiled);
        private readonly string _query;

        public UserSearchQuery(string query)
        {
            _query = (query ?? string.Empty).Trim();
        }

        public async Task<List<MalFriend>> GetUsersAsync()
        {
            var results = new List<MalFriend>();
            if (_query.Length < 2)
                return results;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var usersPageTask = FetchUsersPageAsync(_query);
            var exactProfileTask = UsernamePattern.IsMatch(_query)
                ? FetchDirectProfileAsync(_query)
                : Task.FromResult<MalFriend>(null);

            await Task.WhenAll(usersPageTask, exactProfileTask).ConfigureAwait(false);

            var exactUser = exactProfileTask.Result;
            if (exactUser != null && !string.IsNullOrWhiteSpace(exactUser.User?.Name) && seen.Add(exactUser.User.Name))
                results.Add(exactUser);

            foreach (var entry in usersPageTask.Result)
            {
                if (!string.IsNullOrWhiteSpace(entry.User?.Name) && seen.Add(entry.User.Name))
                    results.Add(entry);
            }

            if (results.Count == 0)
            {
                foreach (var fallback in await FetchPrefixFallbackAsync(_query).ConfigureAwait(false))
                {
                    if (!string.IsNullOrWhiteSpace(fallback.User?.Name) && seen.Add(fallback.User.Name))
                        results.Add(fallback);
                }
            }

            return results;
        }

        private static async Task<List<MalFriend>> FetchUsersPageAsync(string query)
        {
            var list = new List<MalFriend>();
            try
            {
                var uri = new Uri($"https://myanimelist.net/users.php?q={Uri.EscapeDataString(query)}");
                var html = await GetAnonymousRequestResponse(uri).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(html))
                    return list;

                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                var cells = doc.DocumentNode.Descendants("td")
                    .Where(td => (td.Attributes["class"]?.Value ?? string.Empty).Contains("borderClass"));

                foreach (var td in cells)
                {
                    var profileAnchor = td.Descendants("a")
                        .FirstOrDefault(a => (a.Attributes["href"]?.Value ?? string.Empty).Contains("/profile/"));
                    if (profileAnchor == null)
                        continue;

                    var username = ExtractUsernameFromHref(profileAnchor.Attributes["href"]?.Value)
                                   ?? WebUtility.HtmlDecode(profileAnchor.InnerText.Trim());
                    if (string.IsNullOrWhiteSpace(username))
                        continue;

                    var img = td.Descendants("img").FirstOrDefault();
                    var imgUrl = StripImageQuery(img?.Attributes["data-src"]?.Value ?? img?.Attributes["src"]?.Value);

                    var metaNode = td.Descendants("small").FirstOrDefault()
                                   ?? td.Descendants("div")
                                       .FirstOrDefault(d => (d.Attributes["class"]?.Value ?? string.Empty).Contains("lightLink"));
                    var lastOnline = WebUtility.HtmlDecode(metaNode?.InnerText?.Trim() ?? string.Empty);

                    var friend = new MalFriend
                    {
                        Id = username,
                        LastOnline = string.IsNullOrEmpty(lastOnline) ? "MAL Member" : lastOnline
                    };
                    friend.User.Name = username;
                    friend.User.ImgUrl = imgUrl;
                    list.Add(friend);
                }
            }
            catch
            {
            }

            return list;
        }

        private static async Task<MalFriend> FetchDirectProfileAsync(string username)
        {
            try
            {
                var uri = new Uri($"https://myanimelist.net/profile/{Uri.EscapeDataString(username)}");
                var html = await GetAnonymousRequestResponse(uri).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(html))
                    return null;

                if (html.Contains("<title>404 Not Found", StringComparison.OrdinalIgnoreCase) ||
                    html.Contains("error404", StringComparison.OrdinalIgnoreCase))
                    return null;

                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                if (!html.Contains("user-profile", StringComparison.OrdinalIgnoreCase))
                    return null;

                var canonicalName = username;
                var titleText = WebUtility.HtmlDecode(doc.DocumentNode.SelectSingleNode("//title")?.InnerText?.Trim() ?? string.Empty);
                var suffixIdx = titleText.IndexOf("'s Profile", StringComparison.OrdinalIgnoreCase);
                if (suffixIdx > 0)
                    canonicalName = titleText.Substring(0, suffixIdx).Trim();

                var avatarNode = doc.DocumentNode.Descendants("div")
                    .FirstOrDefault(d => (d.Attributes["class"]?.Value ?? string.Empty).Contains("user-image"))
                    ?.Descendants("img").FirstOrDefault();
                var imgUrl = StripImageQuery(avatarNode?.Attributes["data-src"]?.Value ?? avatarNode?.Attributes["src"]?.Value);

                var lastOnline = "Exact username match";
                var statusRows = doc.DocumentNode.Descendants("li")
                    .FirstOrDefault(li => li.InnerText.Contains("Last Online", StringComparison.OrdinalIgnoreCase));
                if (statusRows != null)
                {
                    var spans = statusRows.Descendants("span").ToList();
                    if (spans.Count >= 2)
                    {
                        var val = WebUtility.HtmlDecode(spans[1].InnerText.Trim());
                        if (!string.IsNullOrWhiteSpace(val))
                            lastOnline = $"Last online: {val}";
                    }
                }

                var match = new MalFriend
                {
                    Id = canonicalName,
                    LastOnline = lastOnline
                };
                match.User.Name = canonicalName;
                match.User.ImgUrl = imgUrl;
                return match;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<List<MalFriend>> FetchPrefixFallbackAsync(string query)
        {
            var list = new List<MalFriend>();
            try
            {
                var uri = new Uri($"https://myanimelist.net/search/prefix.json?type=user&keyword={Uri.EscapeDataString(query)}&v=1");
                var json = await GetAnonymousRequestResponse(uri).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json))
                    return list;

                var resp = JsonSerializer.Deserialize<SearchEverywhereResponse>(json, AppJson.Options);
                var items = resp?.Categories?.FirstOrDefault()?.Items;
                if (items == null)
                    return list;

                foreach (var item in items.OrderByDescending(i => i.EsScore).Take(15))
                {
                    if (string.IsNullOrWhiteSpace(item.Name))
                        continue;

                    var friend = new MalFriend
                    {
                        Id = item.Name,
                        LastOnline = "MAL Member"
                    };
                    friend.User.Name = item.Name;
                    friend.User.ImgUrl = item.ImageUrl;
                    list.Add(friend);
                }
            }
            catch
            {
            }

            return list;
        }

        private static string ExtractUsernameFromHref(string href)
        {
            if (string.IsNullOrWhiteSpace(href))
                return null;
            var segments = href.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var profileIdx = Array.LastIndexOf(segments, "profile");
            if (profileIdx >= 0 && profileIdx + 1 < segments.Length)
                return Uri.UnescapeDataString(segments[profileIdx + 1].Split('?')[0]);
            return null;
        }

        private static string StripImageQuery(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return url;
            var idx = url.IndexOf('?');
            return idx > 0 ? url.Substring(0, idx) : url;
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimeGeneralDetailsQuery : Query
    {
        private static readonly ConcurrentDictionary<string, Task<AnimeGeneralDetailsData>> InFlightRequests =
            new(StringComparer.Ordinal);

        public Task<AnimeGeneralDetailsData> GetAnimeDetails(bool force, string id, string title, bool animeMode,
            ApiType? apiOverride = null)
        {
            if (force)
                return GetAnimeDetailsCoreAsync(force: true, id, title, animeMode, apiOverride);

            var key = $"{(animeMode ? "a" : "m")}:{id}";
            if (InFlightRequests.TryGetValue(key, out var existing))
                return existing;

            var tcs = new TaskCompletionSource<AnimeGeneralDetailsData>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!InFlightRequests.TryAdd(key, tcs.Task))
                return InFlightRequests.TryGetValue(key, out var raced) ? raced : GetAnimeDetailsCoreAsync(false, id, title, animeMode, apiOverride);

            _ = ExecuteDeduplicatedAsync(key, tcs, id, title, animeMode, apiOverride);
            return tcs.Task;
        }

        private async Task ExecuteDeduplicatedAsync(string key, TaskCompletionSource<AnimeGeneralDetailsData> tcs,
            string id, string title, bool animeMode, ApiType? apiOverride)
        {
            try
            {
                var result = await GetAnimeDetailsCoreAsync(false, id, title, animeMode, apiOverride).ConfigureAwait(false);
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                InFlightRequests.TryRemove(key, out _);
            }
        }

        private async Task<AnimeGeneralDetailsData> GetAnimeDetailsCoreAsync(bool force, string id, string title, bool animeMode,
            ApiType? apiOverride = null)
        {
            var output = force ? null : await DataCache.RetrieveAnimeSearchResultsData(id, animeMode).ConfigureAwait(false);
            if (output != null)
            {
                CoreLog.Info("AnimeDetails", $"EpSource id={id} source=search-cache eps={output.AllEpisodes}");
                return output;
            }

            try
            {
                var data = await TenraiClient.GetDataAsync($"{(animeMode ? "anime" : "manga")}/{id}/full").ConfigureAwait(false);

                output = BuildFromFullData(data, animeMode, int.Parse(id));
                CoreLog.Info("AnimeDetails", $"EpSource id={id} source=tenrai-full eps={output.AllEpisodes}");

                await DataCache.SaveGeneralDetailsByStatus(id, output, animeMode).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            // both online sources failed: serve the expired v3 cache rather than blank data
            // (not re-saved, so the next open still retries the network first)
            if (output == null)
            {
                output = await DataCache.RetrieveAnimeSearchResultsDataStale(id, animeMode).ConfigureAwait(false);
                if (output != null)
                    CoreLog.Info("AnimeDetails", $"EpSource id={id} source=stale-cache eps={output.AllEpisodes}");
            }

            return output;
        }

        public static AnimeGeneralDetailsData BuildFromFullData(JsonElement data, bool animeMode, int id)
        {
            if (animeMode)
            {
                var output = new AnimeGeneralDetailsData
                {
                    AllEpisodes = GetInt(data, "episodes"),
                    Status = GetString(data, "status"),
                    Type = GetString(data, "type"),
                    AlternateTitle = GetString(data, "title_japanese"),
                    StartDate = ParseDateFromIso(GetNestedString(data, "aired", "from")),
                    EndDate = ParseDateFromIso(GetNestedString(data, "aired", "to")),
                    ImgUrl = PreferLargeImageUrl(data),
                    GlobalScore = (float)GetDouble(data, "score"),
                    Id = GetInt(data, "mal_id"),
                    MalId = GetInt(data, "mal_id"),
                    Rank = GetInt(data, "rank"),
                    Popularity = GetInt(data, "popularity"),
                    FavoritesCount = GetInt(data, "favorites"),
                    MembersCount = GetInt(data, "members"),
                    Season = FormatSeason(GetString(data, "season"), GetInt(data, "year")),
                    Broadcast = GetBroadcastString(data),
                    TrailerUrl = GetTrailerUrl(data),
                    Studios = GetNameList(data, "studios"),
                    Genres = GetNameList(data, "genres"),
                    Themes = GetNameList(data, "themes"),
                    Synopsis = WebUtility.HtmlDecode(GetString(data, "synopsis")),
                    Title = WebUtility.HtmlDecode(GetString(data, "title")),
                    Synonyms = GetStringList(data, "title_synonyms"),
                    Background = WebUtility.HtmlDecode(GetString(data, "background")),
                    Source = GetString(data, "source"),
                    Duration = GetString(data, "duration"),
                    Rating = GetString(data, "rating"),
                    ExplicitGenres = GetNameList(data, "explicit_genres"),
                    Demographics = GetNameList(data, "demographics"),
                    MoreInfo = WebUtility.HtmlDecode(GetString(data, "moreinfo")),
                    Producers = GetNameList(data, "producers"),
                    Licensors = GetNameList(data, "licensors"),
                    Streaming = GetNameList(data, "streaming"),
                    ExternalLinks = GetExternalLinks(data),
                    TitleJapanese = GetString(data, "title_japanese"),
                    TitleEnglish = GetString(data, "title_english"),
                };

                FilterSynonyms(output);
                if ((output.Type == "Movie" || output.AllEpisodes == 1) && output.EndDate == "N/A" &&
                    output.Status == "Finished Airing")
                {
                    output.EndDate = output.StartDate;
                }

                ResourceLocator.EnglishTitlesProvider.AddOrUpdate(id, true, GetString(data, "title_english"));
                return output;
            }

            var manga = new AnimeGeneralDetailsData
            {
                AllEpisodes = GetInt(data, "chapters"),
                AllVolumes = GetInt(data, "volumes"),
                Status = GetString(data, "status"),
                Type = GetString(data, "type"),
                AlternateTitle = GetString(data, "title_japanese"),
                StartDate = ParseDateFromIso(GetNestedString(data, "published", "from")),
                EndDate = ParseDateFromIso(GetNestedString(data, "published", "to")),
                ImgUrl = PreferLargeImageUrl(data),
                GlobalScore = (float)GetDouble(data, "score"),
                Id = GetInt(data, "mal_id"),
                MalId = GetInt(data, "mal_id"),
                Rank = GetInt(data, "rank"),
                Popularity = GetInt(data, "popularity"),
                FavoritesCount = GetInt(data, "favorites"),
                MembersCount = GetInt(data, "members"),
                Studios = GetNameList(data, "serializations"),
                Genres = GetNameList(data, "genres"),
                Themes = GetNameList(data, "themes"),
                Authors = GetJikanAuthors(data, out var jikanAuthorDetails),
                AuthorDetails = jikanAuthorDetails,
                Synopsis = WebUtility.HtmlDecode(GetString(data, "synopsis")),
                Title = WebUtility.HtmlDecode(GetString(data, "title")),
                Synonyms = GetStringList(data, "title_synonyms"),
                Background = WebUtility.HtmlDecode(GetString(data, "background")),
                Source = GetString(data, "source"),
                Duration = GetString(data, "duration"),
                Rating = GetString(data, "rating"),
                ExplicitGenres = GetNameList(data, "explicit_genres"),
                Demographics = GetNameList(data, "demographics"),
                MoreInfo = WebUtility.HtmlDecode(GetString(data, "moreinfo")),
                Producers = GetNameList(data, "producers"),
                Licensors = GetNameList(data, "licensors"),
                ExternalLinks = GetExternalLinks(data),
                TitleJapanese = GetString(data, "title_japanese"),
                TitleEnglish = GetString(data, "title_english"),
            };

            FilterSynonyms(manga);
            ResourceLocator.EnglishTitlesProvider.AddOrUpdate(id, false, GetString(data, "title_english"));
            return manga;
        }

        /// <summary>
        ///     Tenrai hands over whatever synonym AniDB has, which includes stubs like "OP" for
        ///     One Piece. Left alone they end up rendered as an "Alt. Titles" block of noise, so
        ///     anything that cannot plausibly be a title of the thing is dropped.
        /// </summary>
        private static void FilterSynonyms(AnimeGeneralDetailsData data)
        {
            if (data.Synonyms == null)
                return;
            data.Synonyms = data.Synonyms
                .Where(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Length > 2)
                .Where(s => !s.Equals(data.Title, StringComparison.OrdinalIgnoreCase))
                .Where(s => !s.Equals(data.TitleJapanese, StringComparison.OrdinalIgnoreCase))
                .Where(s => !s.Equals(data.TitleEnglish, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        ///     Off-site references, reduced to the few a reader actually wants and relabelled for a
        ///     chip. AniList is deliberately not carried over: it is a competing list and this is a
        ///     MyAnimeList client. The Japanese Wikipedia duplicate is dropped in favour of the
        ///     English one, and the Chinese and schedule-database mirrors are left out as noise.
        /// </summary>
        private static List<AnimeExternalLink> GetExternalLinks(JsonElement data)
        {
            var links = new List<AnimeExternalLink>();
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("external", out var external) ||
                external.ValueKind != JsonValueKind.Array)
                return links;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in external.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                var url = GetString(item, "url");
                var name = GetString(item, "name");
                if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(name))
                    continue;

                var lower = url.ToLowerInvariant();
                if (lower.Contains("anilist.co"))
                    continue;
                var isJapanese = name.Contains("(ja)") || lower.Contains("ja.wikipedia");
                if (isJapanese)
                    continue;
                if (!seen.Add(url))
                    continue;

                links.Add(new AnimeExternalLink
                {
                    Name = name,
                    Url = url,
                    Label = LinkLabel(name, lower)
                });
            }

            return links.OrderBy(l => LinkRank(l.Label)).ThenBy(l => l.Label).ToList();
        }

        private static string LinkLabel(string name, string lowerUrl)
        {
            if (lowerUrl.Contains("wikipedia")) return "Wikipedia";
            if (name.Contains("Official", StringComparison.OrdinalIgnoreCase)) return "Official";
            if (lowerUrl.Contains("youtube.com") || lowerUrl.Contains("youtu.be")) return "YouTube";
            if (lowerUrl.Contains("animenewsnetwork")) return "ANN";
            if (lowerUrl.Contains("twitter.com") || lowerUrl.Contains("x.com") ||
                name.StartsWith("@", StringComparison.Ordinal))
                return name.StartsWith("@", StringComparison.Ordinal) ? name : "X";
            if (lowerUrl.Contains("myanimelist.net")) return "MAL";
            return name;
        }

        /// <summary>
        ///     Chip order. Official first because it is the one a reader clicks most, then the
        ///     reference sites, then everything else alphabetically.
        /// </summary>
        private static int LinkRank(string label) => label switch
        {
            "Official" => 0,
            "YouTube" => 1,
            "Wikipedia" => 2,
            "ANN" => 3,
            "MAL" => 4,
            _ => 10
        };

        private static string Capitalize(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            return char.ToUpper(input[0]) + input.Substring(1);
        }

        private static string FormatSeason(string season, int year)
        {
            var s = Capitalize(season ?? "");
            if (string.IsNullOrEmpty(s))
                return year > 0 ? year.ToString() : "";
            return year > 0 ? $"{s} {year}" : s;
        }

        private static List<JsonElement> GetNameArray(JsonElement el, string prop)
        {
            var list = new List<JsonElement>();
            if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var item in arr.EnumerateArray())
                    list.Add(item.Clone());
            return list;
        }

        private static string GetBroadcastString(JsonElement data) =>
            data.TryGetProperty("broadcast", out var bc) && bc.ValueKind == JsonValueKind.Object ? GetString(bc, "string") : "";

        private static string GetTrailerUrl(JsonElement data)
        {
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("trailer", out var trailer) || trailer.ValueKind != JsonValueKind.Object)
                return "";
            var embed = GetString(trailer, "embed_url");
            return !string.IsNullOrEmpty(embed) ? embed : GetString(trailer, "url");
        }

        private static List<string> GetJikanAuthors(JsonElement data, out List<AuthorInfo> details)
        {
            var list = new List<string>();
            details = new List<AuthorInfo>();
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("authors", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var item in arr.EnumerateArray())
            {
                var name = GetNestedString(item, "author", "name");
                if (string.IsNullOrEmpty(name))
                    name = GetString(item, "name");
                var id = GetNestedInt(item, "author", "mal_id");
                if (id <= 0)
                    id = GetInt(item, "mal_id");
                var role = GetString(item, "role");
                if (!string.IsNullOrEmpty(name))
                {
                    list.Add(name);
                    details.Add(new AuthorInfo
                    {
                        Id = id,
                        Name = name,
                        Role = role
                    });
                }
            }
            return list;
        }

        private static List<string> GetNameList(JsonElement el, string prop)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
                return new List<string>();
            var list = new List<string>();
            foreach (var item in arr.EnumerateArray())
            {
                var name = GetString(item, "name");
                if (!string.IsNullOrEmpty(name))
                    list.Add(name);
            }
            return list;
        }

        private static string GetString(JsonElement el, string prop) =>
            el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "";

        private static int GetInt(JsonElement el, string prop) =>
            el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

        private static double GetDouble(JsonElement el, string prop) =>
            el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;

        private static string PreferLargeImageUrl(JsonElement data)
        {
            var large = GetNestedString(data, "images", "jpg", "large_image_url");
            if (!string.IsNullOrWhiteSpace(large))
                return large;
            return GetNestedString(data, "images", "jpg", "image_url");
        }

        private static string GetNestedString(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
            {
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out el)) return "";
            }
            return GetString(el, props.Last());
        }

        private static int GetNestedInt(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
            {
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out el)) return 0;
            }
            return GetInt(el, props.Last());
        }

        private static List<string> GetStringList(JsonElement el, string prop)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
                return new List<string>();
            var list = new List<string>();
            foreach (var item in arr.EnumerateArray())
                list.Add(item.GetString() ?? "");
            return list;
        }

        private static List<string> GetNestedStringList(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
            {
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out el)) return new List<string>();
            }
            return GetStringList(el, props.Last());
        }

        private static string ParseDateFromIso(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "N/A";
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return "N/A";
        }
    }
}
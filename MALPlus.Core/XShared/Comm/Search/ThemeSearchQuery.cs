using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MALPlus.XShared.Comm.Search
{
    public sealed class ThemeSearchResultItem
    {
        public int AnimeId { get; set; }
        public string AnimeTitle { get; set; }
        public string ImgUrl { get; set; }
        public string ThemeType { get; set; } // "OP" or "ED"
        public int Sequence { get; set; } = 1;
        public string SongText { get; set; }
        public double Score { get; set; }
        public string Subtitle => string.IsNullOrWhiteSpace(ThemeType) ? AnimeTitle : $"{ThemeType} · {AnimeTitle}";
    }

    /// <summary>
    ///     Searches Tenrai for anime matching a theme song artist or song title
    ///     (<c>theme_artist</c> / <c>theme_title</c> / <c>theme_type</c>), then batch-fetches
    ///     <c>/anime/{id}/full?ids=...</c> to extract and return the matching OP/ED songs.
    /// </summary>
    public static class ThemeSearchQuery
    {
        private static readonly Regex LeadingIndexRegex = new Regex(@"^\s*\d+\s*:\s*", RegexOptions.Compiled);

        public static string BuildAnimeThemeSearchEndpoint(
            string query,
            bool byTitle = false,
            string themeType = null,
            int limit = 20)
        {
            var safeLimit = Math.Clamp(limit, 1, 25);
            var param = byTitle ? "theme_title" : "theme_artist";
            var parts = new List<string>
            {
                $"{param}={Uri.EscapeDataString((query ?? string.Empty).Trim())}",
                "order_by=popularity",
                "sort=asc",
                $"limit={safeLimit}"
            };

            if (!string.IsNullOrWhiteSpace(themeType))
            {
                var normalized = themeType.Trim().ToLowerInvariant();
                if (normalized == "opening" || normalized == "ending")
                    parts.Add($"theme_type={normalized}");
            }

            return "anime?" + string.Join("&", parts);
        }

        public static string BuildBatchFullEndpoint(IReadOnlyList<int> animeIds)
        {
            if (animeIds == null || animeIds.Count == 0)
                return null;

            var distinct = animeIds.Where(id => id > 0).Distinct().Take(25).ToList();
            if (distinct.Count == 0)
                return null;

            var first = distinct[0];
            var others = distinct.Skip(1).ToList();
            return others.Count > 0
                ? $"anime/{first}/full?ids={string.Join(",", others)}"
                : $"anime/{first}/full";
        }

        public static async Task<List<ThemeSearchResultItem>> SearchAsync(
            string query,
            string themeType = null,
            int limit = 50)
        {
            var trimmed = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return new List<ThemeSearchResultItem>();

            var branchLimit = Math.Clamp(limit, 1, 25);
            var titleEndpoint = ContentFilter.Query(BuildAnimeThemeSearchEndpoint(trimmed, byTitle: true, themeType, branchLimit));
            var artistEndpoint = ContentFilter.Query(BuildAnimeThemeSearchEndpoint(trimmed, byTitle: false, themeType, branchLimit));
            var animeEndpoint = ContentFilter.Query(BuildAnimeTitleSearchEndpoint(trimmed, themeType, branchLimit));

            var titleTask = SafeGetPaginatedIdsAsync(titleEndpoint);
            var artistTask = SafeGetPaginatedIdsAsync(artistEndpoint);
            var animeTask = SafeGetPaginatedIdsAsync(animeEndpoint);

            await Task.WhenAll(titleTask, artistTask, animeTask).ConfigureAwait(false);

            var ids = new List<int>();
            var seen = new HashSet<int>();
            foreach (var list in new[] { titleTask.Result, artistTask.Result, animeTask.Result })
            {
                foreach (var id in list)
                {
                    if (seen.Add(id))
                        ids.Add(id);
                }
            }

            if (ids.Count == 0)
                return new List<ThemeSearchResultItem>();

            var output = new List<ThemeSearchResultItem>();
            for (int i = 0; i < ids.Count && i < 50; i += 25)
            {
                var chunk = ids.Skip(i).Take(25).ToList();
                var fullEndpoint = BuildBatchFullEndpoint(chunk);
                if (string.IsNullOrEmpty(fullEndpoint))
                    continue;

                var raw = await TenraiClient.GetRawJsonAsync(ContentFilter.Query(fullEndpoint)).ConfigureAwait(false);
                if (string.IsNullOrEmpty(raw))
                    continue;

                using var doc = JsonDocument.Parse(raw);
                output.AddRange(ParseBatchFullEnvelope(doc.RootElement, trimmed, themeType));
            }

            return OrderByRelevance(output, trimmed);
        }

        /// <summary>
        ///     Orders merged branch results by how directly they answer the query:
        ///     an anime whose title is the query first, then titles starting with
        ///     it, then containing it (stable within a tier, score breaks ties).
        ///     Without this the song-title branch came first wholesale, so a
        ///     search for "Naruto" opened with movie endings that merely
        ///     contain the word instead of the series' own themes.
        /// </summary>
        public static List<ThemeSearchResultItem> OrderByRelevance(List<ThemeSearchResultItem> items, string query)
        {
            if (items == null || items.Count == 0)
                return items ?? new List<ThemeSearchResultItem>();

            var q = NormalizeKey(query);
            return items
                .OrderBy(i => TitleTier(NormalizeKey(i.AnimeTitle), q))
                .ThenByDescending(i => i.Score)
                .ToList();
        }

        private static int TitleTier(string normalizedTitle, string normalizedQuery)
        {
            if (string.IsNullOrEmpty(normalizedQuery))
                return 3;
            if (normalizedTitle == normalizedQuery)
                return 0;
            if (normalizedTitle.StartsWith(normalizedQuery, StringComparison.Ordinal))
                return 1;
            if (normalizedTitle.Contains(normalizedQuery))
                return 2;
            return 3;
        }

        private static string NormalizeKey(string s) =>
            string.Concat((s ?? string.Empty).Where(char.IsLetterOrDigit)).ToLowerInvariant();

        public static List<ThemeSearchResultItem> ParseBatchFullEnvelope(
            JsonElement root,
            string query,
            string themeType = null)
        {
            var output = new List<ThemeSearchResultItem>();
            if (root.ValueKind != JsonValueKind.Object)
                return output;

            if (root.TryGetProperty("data", out var data))
                output.AddRange(ParseBatchFullThemes(data, query, themeType));

            // Batched /anime/{id}/full?ids=... returns the primary anime in `data` and the rest in `included`.
            if (root.TryGetProperty("included", out var included))
                output.AddRange(ParseBatchFullThemes(included, query, themeType));

            return output;
        }

        public static string BuildAnimeTitleSearchEndpoint(
            string query,
            string themeType = null,
            int limit = 10)
        {
            var safeLimit = Math.Clamp(limit, 1, 25);
            var parts = new List<string>
            {
                $"q={Uri.EscapeDataString((query ?? string.Empty).Trim())}",
                "order_by=popularity",
                "sort=asc",
                $"limit={safeLimit}"
            };

            if (!string.IsNullOrWhiteSpace(themeType))
            {
                var normalized = themeType.Trim().ToLowerInvariant();
                if (normalized == "opening" || normalized == "ending")
                    parts.Add($"theme_type={normalized}");
            }

            return "anime?" + string.Join("&", parts);
        }

        private static async Task<List<int>> SafeGetPaginatedIdsAsync(string endpoint)
        {
            var ids = new List<int>();
            try
            {
                var (animeItems, _) = await TenraiClient.GetPaginatedAsync(endpoint).ConfigureAwait(false);
                if (animeItems == null)
                    return ids;

                foreach (var item in animeItems)
                {
                    if (item.TryGetProperty("mal_id", out var idProp) && idProp.ValueKind == JsonValueKind.Number)
                        ids.Add(idProp.GetInt32());
                }
            }
            catch
            {
                // Ignore individual branch failure so the other search branches still return results.
            }

            return ids;
        }

        public static List<ThemeSearchResultItem> ParseBatchFullThemes(
            JsonElement data,
            string query,
            string themeType = null)
        {
            var output = new List<ThemeSearchResultItem>();
            var words = (query ?? string.Empty)
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (data.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in data.EnumerateArray())
                    CollectEntryThemes(entry, words, themeType, output);
            }
            else if (data.ValueKind == JsonValueKind.Object)
            {
                CollectEntryThemes(data, words, themeType, output);
            }

            return output;
        }

        private static void CollectEntryThemes(
            JsonElement entry,
            string[] queryWords,
            string themeType,
            List<ThemeSearchResultItem> output)
        {
            if (entry.ValueKind != JsonValueKind.Object)
                return;

            var animeId = entry.TryGetProperty("mal_id", out var idProp) && idProp.ValueKind == JsonValueKind.Number
                ? idProp.GetInt32()
                : 0;
            var animeTitle = entry.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String
                ? WebUtility.HtmlDecode(titleProp.GetString())
                : string.Empty;
            if (animeId <= 0 || string.IsNullOrWhiteSpace(animeTitle))
                return;

            var imgUrl = ExtractImageUrl(entry);
            var score = entry.TryGetProperty("score", out var scoreProp) && scoreProp.ValueKind == JsonValueKind.Number
                ? scoreProp.GetDouble()
                : 0.0;

            if (!entry.TryGetProperty("theme", out var themeEl) || themeEl.ValueKind != JsonValueKind.Object)
                return;

            var normalizedType = themeType?.Trim().ToLowerInvariant();
            var includeOp = string.IsNullOrEmpty(normalizedType) || normalizedType == "opening";
            var includeEd = string.IsNullOrEmpty(normalizedType) || normalizedType == "ending";

            var candidateSongs = new List<(string Kind, int Sequence, string Text)>();
            if (includeOp && themeEl.TryGetProperty("openings", out var ops) && ops.ValueKind == JsonValueKind.Array)
            {
                int idx = 1;
                foreach (var op in ops.EnumerateArray())
                {
                    if (op.ValueKind == JsonValueKind.String)
                    {
                        var (seq, text) = ParseSongLine(op.GetString(), idx);
                        if (!string.IsNullOrWhiteSpace(text))
                            candidateSongs.Add(("OP", seq, text));
                    }
                    idx++;
                }
            }

            if (includeEd && themeEl.TryGetProperty("endings", out var eds) && eds.ValueKind == JsonValueKind.Array)
            {
                int idx = 1;
                foreach (var ed in eds.EnumerateArray())
                {
                    if (ed.ValueKind == JsonValueKind.String)
                    {
                        var (seq, text) = ParseSongLine(ed.GetString(), idx);
                        if (!string.IsNullOrWhiteSpace(text))
                            candidateSongs.Add(("ED", seq, text));
                    }
                    idx++;
                }
            }

            if (candidateSongs.Count == 0)
                return;

            var matched = queryWords.Length > 0
                ? candidateSongs.Where(s => queryWords.All(w => s.Text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList()
                : candidateSongs;

            // If Tenrai matched via alias/credit and exact words weren't in the string, keep the candidate songs of the requested type.
            var finalSongs = matched.Count > 0 ? matched : candidateSongs;
            foreach (var (kind, seq, text) in finalSongs)
            {
                output.Add(new ThemeSearchResultItem
                {
                    AnimeId = animeId,
                    AnimeTitle = animeTitle,
                    ImgUrl = imgUrl,
                    ThemeType = kind,
                    Sequence = seq,
                    SongText = text,
                    Score = score
                });
            }
        }

        private static (int Sequence, string Text) ParseSongLine(string raw, int fallbackSeq)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return (fallbackSeq, string.Empty);
            var decoded = WebUtility.HtmlDecode(raw).Trim();
            var match = LeadingIndexRegex.Match(decoded);
            var seq = fallbackSeq;
            if (match.Success && int.TryParse(new string(match.Value.Where(char.IsDigit).ToArray()), out var parsed) && parsed > 0)
                seq = parsed;
            return (seq, LeadingIndexRegex.Replace(decoded, string.Empty).Trim());
        }

        private static string ExtractImageUrl(JsonElement entry)
        {
            if (entry.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Object)
            {
                if (images.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == JsonValueKind.Object)
                {
                    if (jpg.TryGetProperty("large_image_url", out var large) && large.ValueKind == JsonValueKind.String)
                        return large.GetString();
                    if (jpg.TryGetProperty("image_url", out var url) && url.ValueKind == JsonValueKind.String)
                        return url.GetString();
                }
            }
            return string.Empty;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Models.Misc;

namespace MALPlus.XShared.Comm.Discovery
{
    /// <summary>
    ///     Tenrai API client for MyAnimeList Interest Stacks
    ///     (/stacks, /anime/{id}/stacks, /manga/{id}/stacks, /stacks/{id}).
    /// </summary>
    public static class InterestStacksQuery
    {
        public static async Task<(List<InterestStackSummary> Items, bool HasNextPage)> GetStacksAsync(
            string query = null,
            string stackType = null,
            int? animeId = null,
            int? mangaId = null,
            bool? hasNotes = null,
            string orderBy = null,
            int page = 1,
            int limit = 20,
            CancellationToken cancellationToken = default)
        {
            var qs = new List<string>
            {
                $"page={Math.Max(1, page)}",
                $"limit={Math.Clamp(limit, 1, 50)}"
            };

            if (!string.IsNullOrWhiteSpace(query))
                qs.Add($"q={Uri.EscapeDataString(query.Trim())}");
            if (!string.IsNullOrWhiteSpace(stackType))
                qs.Add($"stack_type={Uri.EscapeDataString(stackType)}");
            if (animeId.HasValue && animeId.Value > 0)
                qs.Add($"anime_ids={animeId.Value}");
            if (mangaId.HasValue && mangaId.Value > 0)
                qs.Add($"manga_ids={mangaId.Value}");
            if (hasNotes.HasValue)
                qs.Add($"has_notes={(hasNotes.Value ? "true" : "false")}");
            if (!string.IsNullOrWhiteSpace(orderBy))
                qs.Add($"order_by={Uri.EscapeDataString(orderBy)}");

            var endpoint = "stacks?" + string.Join("&", qs);
            var (rawItems, hasNext, _) = await TenraiClient.GetPaginatedWithLastPageAsync(endpoint, cancellationToken);
            return (ParseSummaries(rawItems), hasNext);
        }

        public static async Task<(List<InterestStackSummary> Items, bool HasNextPage)> GetMediaStacksAsync(
            int malId,
            bool isAnime,
            bool? hasNotes = null,
            int page = 1,
            int limit = 20,
            CancellationToken cancellationToken = default)
        {
            if (malId <= 0)
                return (new List<InterestStackSummary>(), false);

            var mediaSegment = isAnime ? "anime" : "manga";
            var qs = new List<string>
            {
                $"page={Math.Max(1, page)}",
                $"limit={Math.Clamp(limit, 1, 50)}"
            };

            if (hasNotes.HasValue)
                qs.Add($"has_notes={(hasNotes.Value ? "true" : "false")}");

            var endpoint = $"{mediaSegment}/{malId}/stacks?" + string.Join("&", qs);
            var (rawItems, hasNext, _) = await TenraiClient.GetPaginatedWithLastPageAsync(endpoint, cancellationToken);
            return (ParseSummaries(rawItems), hasNext);
        }

        public static async Task<InterestStackDetail> GetStackDetailAsync(int stackId, CancellationToken cancellationToken = default)
        {
            if (stackId <= 0)
                return null;

            cancellationToken.ThrowIfCancellationRequested();
            var data = await TenraiClient.GetDataAsync($"stacks/{stackId}");
            if (data.ValueKind != JsonValueKind.Object)
                return null;

            return ParseDetail(data);
        }

        public static List<InterestStackSummary> ParseSummaries(IEnumerable<JsonElement> rawItems)
        {
            var result = new List<InterestStackSummary>();
            if (rawItems == null)
                return result;

            foreach (var item in rawItems)
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                var summary = new InterestStackSummary();
                PopulateSummary(item, summary);
                if (summary.MalId > 0)
                    result.Add(summary);
            }

            return result;
        }

        public static InterestStackDetail ParseDetail(JsonElement data)
        {
            var detail = new InterestStackDetail();
            PopulateSummary(data, detail);
            var isAnime = detail.IsAnime;

            if (data.TryGetProperty("entries", out var entriesEl) && entriesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entryEl in entriesEl.EnumerateArray())
                {
                    if (entryEl.ValueKind != JsonValueKind.Object)
                        continue;

                    var entry = new InterestStackEntry
                    {
                        Position = GetInt(entryEl, "position"),
                        MalId = GetInt(entryEl, "mal_id"),
                        Url = GetString(entryEl, "url"),
                        ImageUrl = GetImageUrl(entryEl),
                        Title = GetString(entryEl, "title"),
                        TitleEnglish = GetString(entryEl, "title_english"),
                        Type = GetString(entryEl, "type"),
                        AuthorScore = GetNullableInt(entryEl, "author_score"),
                        Note = GetString(entryEl, "note"),
                        Episodes = GetNullableInt(entryEl, isAnime ? "episodes" : "chapters") ?? GetNullableInt(entryEl, "episodes"),
                        AiredFromYear = GetNullableInt(entryEl, "aired_from_year") ?? GetNullableInt(entryEl, "published_from_year"),
                        IsAnime = isAnime
                    };

                    if (entry.MalId > 0)
                        detail.Entries.Add(entry);
                }
            }

            return detail;
        }

        private static void PopulateSummary(JsonElement el, InterestStackSummary target)
        {
            target.MalId = GetInt(el, "mal_id");
            target.Url = GetString(el, "url");
            target.StackType = GetString(el, "stack_type") ?? "anime";
            target.Title = GetString(el, "title") ?? string.Empty;
            target.Description = GetString(el, "description") ?? string.Empty;
            target.AuthorUsername = GetString(el, "author_username") ?? string.Empty;
            target.AuthorUrl = GetString(el, "author_url") ?? string.Empty;
            target.IsOfficial = GetBool(el, "is_official");
            target.IsChallenge = GetBool(el, "is_challenge");
            target.IsSpoiler = GetBool(el, "is_spoiler");
            target.RestackCount = GetInt(el, "restack_count");
            target.EntryCount = GetInt(el, "entry_count");
            target.CreatedAt = GetDateTime(el, "created_at");
        }

        private static string GetImageUrl(JsonElement entryEl)
        {
            if (!entryEl.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Object)
                return string.Empty;

            foreach (var format in new[] { "webp", "jpg" })
            {
                if (images.TryGetProperty(format, out var fObj) && fObj.ValueKind == JsonValueKind.Object)
                {
                    var large = GetString(fObj, "large_image_url");
                    if (!string.IsNullOrWhiteSpace(large)) return large;
                    var normal = GetString(fObj, "image_url");
                    if (!string.IsNullOrWhiteSpace(normal)) return normal;
                }
            }

            return string.Empty;
        }

        private static string GetString(JsonElement el, string name)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
                return prop.GetString();
            return null;
        }

        private static int GetInt(JsonElement el, string name)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
                return val;
            return 0;
        }

        private static int? GetNullableInt(JsonElement el, string name)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
                return val;
            return null;
        }

        private static bool GetBool(JsonElement el, string name)
        {
            return el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;
        }

        private static DateTime? GetDateTime(JsonElement el, string name)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(prop.GetString(), out var dto))
                return dto.UtcDateTime;
            return null;
        }
    }
}

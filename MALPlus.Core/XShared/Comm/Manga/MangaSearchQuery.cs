using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Manga
{
    public class MangaSearchQuery : Query
    {
        private readonly string _query;
        private readonly bool? _adapted;
        private readonly bool? _unknownChapters;
        private readonly bool? _unknownVolumes;

        public MangaSearchQuery(string query, bool? adapted = null, bool? unknownChapters = null, bool? unknownVolumes = null)
        {
            _query = query;
            _adapted = adapted;
            _unknownChapters = unknownChapters;
            _unknownVolumes = unknownVolumes;
        }

        public static string BuildTenraiEndpoint(string query, bool? adapted = null, bool? unknownChapters = null, bool? unknownVolumes = null)
        {
            var parts = new List<string>
            {
                $"q={Uri.EscapeDataString(Utilities.CleanAnimeTitle(query))}",
                "order_by=popularity",
                "sort=asc"
            };
            if (adapted.HasValue)
                parts.Add($"adapted={(adapted.Value ? "true" : "false")}");
            if (unknownChapters.HasValue)
                parts.Add($"unknown_chapters={(unknownChapters.Value ? "true" : "false")}");
            if (unknownVolumes.HasValue)
                parts.Add($"unknown_volumes={(unknownVolumes.Value ? "true" : "false")}");
            return "manga?" + string.Join("&", parts);
        }

        public async Task<List<AnimeGeneralDetailsData>> GetSearchResults()
        {
            var output = new List<AnimeGeneralDetailsData>();

            try
            {
                var endpoint = BuildTenraiEndpoint(_query, _adapted, _unknownChapters, _unknownVolumes);
                var (items, _) = await TenraiClient.GetPaginatedAsync(ContentFilter.Query(endpoint));

                foreach (var result in items)
                {
                    if (ContentFilter.IsHiddenMangaBySetting(result))
                        continue;

                    output.Add(new AnimeGeneralDetailsData
                    {
                        Id = GetInt(result, "mal_id"),
                        AllVolumes = GetInt(result, "volumes"),
                        Title = GetString(result, "title"),
                        ImgUrl = GetNestedString(result, "images", "jpg", "image_url"),
                        Type = GetString(result, "type"),
                        Synopsis = GetString(result, "synopsis"),
                        MalId = GetInt(result, "mal_id"),
                        GlobalScore = (float)GetDouble(result, "score"),
                        Status = "Unknown"
                    });
                }
            }
            catch
            {
                // fallthrough
            }

            return output;
        }

        private static string GetString(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "";

        private static int GetInt(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

        private static double GetDouble(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;

        private static string GetNestedString(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
                if (!el.TryGetProperty(prop, out el)) return "";
            return GetString(el, props.Last());
        }
    }
}
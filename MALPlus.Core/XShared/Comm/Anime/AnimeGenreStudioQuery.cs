using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimeGenreStudioQuery : Query
    {
        private readonly AnimeStudios _studio;
        private readonly int _page;
        private readonly AnimeGenreSearch _genre;
        private readonly bool _genreMode;

        public AnimeGenreStudioQuery(AnimeGenreSearch genre, int page = 1)
        {
            _genre = genre;
            _page = page;
            _genreMode = true;
        }

        public AnimeGenreStudioQuery(AnimeStudios studio, int page = 1)
        {
            _studio = studio;
            _page = page;
            _genreMode = false;
        }

        public bool HasNextPage { get; set; } = true;

        public async Task<List<AnimeGeneralDetailsData>> GetAnime()
        {
            // The mode is part of the key for the same reason it is part of the home cache key: a genre
            // page fetched under one setting is not the answer to the question asked under another, and
            // the served-from-cache shortcut below would hand it over untouched.
            var cacheKey = _genreMode
                ? $"genre_v12_{_genre}_{ContentFilter.CacheTag}_{_page}"
                : $"studio_v12_{_studio}_{ContentFilter.CacheTag}_{_page}";
            var cacheRegion = _genreMode ? "AnimesByGenre" : "AnimesByStudio";
            var output = await DataCache.RetrieveData<List<AnimeGeneralDetailsData>>(cacheKey, cacheRegion, 1)
                         ?? new List<AnimeGeneralDetailsData>();
            if (output.Count > 0)
                return output;

            try
            {
                var endpoint = _genreMode
? ContentFilter.Query($"anime?genres={(int)_genre}&page={_page}&order_by=score&sort=desc&limit=25")
        : ContentFilter.Query($"anime?producers={(int)_studio}&page={_page}&order_by=score&sort=desc&limit=25");

                var (items, hasNext) = await TenraiClient.GetPaginatedAsync(endpoint);
                HasNextPage = hasNext;

                foreach (var entry in items)
                {
                    // The query already refuses the explicit tier for Mature; this is the second line of
                    // defence for a source that ignores the parameter or a response that predates the
                    // setting, and it runs before the row is built so nothing downstream sees it.
                    if (!ContentFilter.UsesSourceFilter &&
                        ContentFilter.IsHiddenBySetting(GetString(entry, "rating")))
                        continue;

                    output.Add(new AnimeGeneralDetailsData
                    {
                        Title = GetString(entry, "title"),
                        MalId = GetInt(entry, "mal_id"),
                        Id = GetInt(entry, "mal_id"),
                        ImgUrl = GetNestedString(entry, "images", "jpg", "image_url"),
                        AllEpisodes = GetInt(entry, "episodes"),
                        GlobalScore = (float)GetDouble(entry, "score"),
                        Type = GetString(entry, "type"),
                        Status = GetString(entry, "status"),
                        Genres = GetGenreNames(entry),
                        StartDate = GetString(entry, "aired")
                    });
                }
            }
            catch (Exception ex)
            {
                return output;
            }

            if (output.Count > 0)
                await DataCache.SaveData(output, cacheKey, cacheRegion);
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

        private static List<string> GetGenreNames(JsonElement el)
        {
            if (!el.TryGetProperty("genres", out var genres) || genres.ValueKind != JsonValueKind.Array)
                return new List<string>();
            var list = new List<string>();
            foreach (var g in genres.EnumerateArray())
            {
                if (g.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                    list.Add(name.GetString());
            }
            return list;
        }
    }
}

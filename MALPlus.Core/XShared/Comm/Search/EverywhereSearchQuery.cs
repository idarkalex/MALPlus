using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.Models.Models.ApiResponses;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Search
{
    public class EverywhereSearchQuery : Query
    {
        public async Task<SearchEverywhereResponse> GetResult(string query)
        {
            try
            {
                var categories = new List<Category>();

                try
                {
                    var animeTask = SearchTenraiCategory("anime", query, "anime");
                    var mangaTask = SearchTenraiCategory("manga", query, "manga");
                    var charTask = SearchTenraiCategory("characters", query, "character");
                    await Task.WhenAll(animeTask, mangaTask, charTask);
                    if (animeTask.Result.Count > 0) categories.Add(new Category { Type = "anime", Items = animeTask.Result });
                    if (mangaTask.Result.Count > 0) categories.Add(new Category { Type = "manga", Items = mangaTask.Result });
                    if (charTask.Result.Count > 0) categories.Add(new Category { Type = "character", Items = charTask.Result });
                }
                catch { }

                try
                {
                    var escaped = Uri.EscapeDataString(query ?? string.Empty);
                    var jsonUser = await _client.GetStringAsync(
                        $"https://myanimelist.net/search/prefix.json?type=user&keyword={escaped}&v=1");
                    var userResponse = JsonSerializer.Deserialize<SearchEverywhereResponse>(jsonUser, AppJson.Options);
                    if (userResponse?.Categories?.Any() == true)
                    {
                        userResponse.Categories[0].Items =
                            userResponse.Categories[0].Items.OrderByDescending(item => item.EsScore).Take(10).ToList();
                        categories.Add(userResponse.Categories.First());
                    }
                }
                catch { }

                if (categories.Count > 0)
                    return new SearchEverywhereResponse { Categories = categories };

                var json = await _client.GetStringAsync(
                    $"https://myanimelist.net/search/prefix.json?type=all&keyword={Uri.EscapeDataString(query ?? string.Empty)}&v=1");
                return JsonSerializer.Deserialize<SearchEverywhereResponse>(json, AppJson.Options);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private async Task<List<Item>> SearchTenraiCategory(string endpoint, string query, string type)
        {
            try
            {
                var pop = endpoint == "characters" ? "" : "&order_by=popularity&sort=asc";
                var (items, _) = await TenraiClient.GetPaginatedAsync(ContentFilter.Query($"{endpoint}?q={Uri.EscapeDataString(MALPlus.XShared.Utils.Utilities.CleanAnimeTitle(query))}{pop}"));
                return items.Take(10).Where(el =>
                {
                    if (type == "anime" && !ContentFilter.UsesSourceFilter)
                    {
                        var r = el.TryGetProperty("rating", out var rp) && rp.ValueKind == System.Text.Json.JsonValueKind.String ? rp.GetString() : "";
                        if (ContentFilter.IsHiddenBySetting(r))
                            return false;
                    }
                    else if (type == "manga" && ContentFilter.IsHiddenMangaBySetting(el))
                    {
                        return false;
                    }
                    return true;
                }).Select(el =>
                {
                    var id = el.TryGetProperty("mal_id", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number ? p.GetInt32() : 0;
                    var title = el.TryGetProperty("title", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.String ? tp.GetString() : "";
                    var img = "";
                    if (el.TryGetProperty("images", out var imgs) && imgs.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        if (imgs.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == System.Text.Json.JsonValueKind.Object)
                            if (jpg.TryGetProperty("image_url", out var url) && url.ValueKind == System.Text.Json.JsonValueKind.String)
                                img = url.GetString();
                    }
                    string scoreStr = "";
                    if (el.TryGetProperty("score", out var sp) && sp.ValueKind == System.Text.Json.JsonValueKind.Number) scoreStr = sp.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string mediaType = "";
                    if (el.TryGetProperty("type", out var ty) && ty.ValueKind == System.Text.Json.JsonValueKind.String) mediaType = ty.GetString();
                    var urlStr = $"https://myanimelist.net/{type}/{id}";
                    var payload = new Payload { Score = scoreStr, MediaType = mediaType };
                    double esScore = 0;
                    if (el.TryGetProperty("score", out var sc2) && sc2.ValueKind == System.Text.Json.JsonValueKind.Number) esScore = sc2.GetDouble();
                    if (esScore == 0) esScore = 1.0;
                    return new Item { Id = id, Type = type, Name = title, Url = urlStr, ImageUrl = img, ThumbnailUrl = img, EsScore = esScore, Payload = payload };
                }).Where(i => i.Id > 0 && !string.IsNullOrEmpty(i.Name)).ToList();
            }
            catch { return new List<Item>(); }
        }
    }
}

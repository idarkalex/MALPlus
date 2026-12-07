using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimePersonalizedRecommendationsQuery : Query
    {
        private readonly bool _anime;

        private static string _animePlacement;
        private static string _mangaPlacement;

        public AnimePersonalizedRecommendationsQuery(bool anime)
        {
            _anime = anime;
        }

        private async Task InitPlacements()
        {
            var client = await ResourceLocator.MalHttpContextProvider.GetHttpContextAsync();
            var raw = await (await client.GetAsync("")).Content.ReadAsStringAsync();
            var doc = new HtmlDocument();
            doc.LoadHtml(raw);
            try
            {
                _animePlacement =
                    doc.FirstOfDescendantsWithId("div", "v-auto-recommendation-personalized_anime").Attributes[
                        "data-placement"].Value;
            }
            catch (Exception)
            {
                //not present
            }

            try
            {
                _mangaPlacement =
                    doc.FirstOfDescendantsWithId("div", "v-auto-recommendation-personalized_manga").Attributes[
                        "data-placement"].Value;
            }
            catch (Exception)
            {
                //not present
            }

            if (_animePlacement == null && _mangaPlacement == null)
            {
                throw new Exception();
            }
        }

        public async Task<List<AnimePersonalizedRecommendationData>> GetPersonalizedRecommendations(bool force = false)
        {
            var possibleData = force ? null : await
                DataCache.RetrieveData<List<AnimePersonalizedRecommendationData>>("personalized_suggestions", _anime ? "Anime" : "Manga", 1);
            if (possibleData?.Any() ?? false)
                return possibleData;

            if (_animePlacement == null && _mangaPlacement == null)
            {
                try
                {
                    await InitPlacements();
                }
                catch (Exception)
                {
                    return new List<AnimePersonalizedRecommendationData>();
                }
            }

            var client = await ResourceLocator.MalHttpContextProvider.GetHttpContextAsync();

            var raw =
                await (await client.GetAsync(
                        $"https://myanimelist.net/auto_recommendation/personalized_suggestions.json?placement={(_anime ? _animePlacement : _mangaPlacement)}"))
                    .Content.ReadAsStringAsync();
            var data =  JsonSerializer.Deserialize<List<AnimePersonalizedRecommendationData>>(raw, AppJson.Options) ?? new List<AnimePersonalizedRecommendationData>();

            await DataCache.SaveData(data, "personalized_suggestions", _anime ? "Anime" : "Manga");

            return data;
        }
    }
}

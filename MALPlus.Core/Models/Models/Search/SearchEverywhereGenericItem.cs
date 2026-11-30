using System;
using System.Collections.Generic;
using System.Text;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.ApiResponses;

namespace MALPlus.Models.Models.Search
{
    public abstract class SearchEverywhereGenericItem : ISearchEverywhereItem
    {
        public Item Item { get; set; }

        public SearchEverywhereGenericItem(Item item)
        {
            Item = item;
        }
    }

    public class SearchEverywhereAnimeItem : SearchEverywhereGenericItem
    {
        public SearchEverywhereAnimeItem(Item item) : base(item)
        {
        }
    }

    public class SearchEverywhereMangaItem : SearchEverywhereGenericItem
    {
        public SearchEverywhereMangaItem(Item item) : base(item)
        {
        }
    }

    public class SearchEverywhereCharacterItem : SearchEverywhereGenericItem
    {
        public SearchEverywhereCharacterItem(Item item) : base(item)
        {
        }
    }

    public class SearchEverywherePersonItem : SearchEverywhereGenericItem
    {
        public SearchEverywherePersonItem(Item item) : base(item)
        {
        }
    }

    public class SearchEverywhereUserItem : SearchEverywhereGenericItem
    {
        public SearchEverywhereUserItem(Item item) : base(item)
        {
        }
    }

    public class SearchEverywhereStudioItem : ISearchEverywhereItem
    {
        public AnimeStudios Studio { get; }
        public int MalId { get; }
        public string Name { get; }
        public string IconUrl { get; set; }

        public SearchEverywhereStudioItem(AnimeStudios studio, int malId, string name, string iconUrl = "")
        {
            Studio = studio;
            MalId = malId;
            Name = name;
            IconUrl = iconUrl ?? "";
        }
    }
}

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

        /// <summary>Media format ("TV", "MOVIE", "ONA"...) in the casing the app's chips use.</summary>
        public string FormatChipText =>
            (Item?.Payload?.MediaType ?? string.Empty).Trim().ToUpperInvariant();

        /// <summary>
        ///     Section of the entry ("ANIME", "MANGA", "CHARACTER"...) when it adds something the
        ///     format chip does not already say: a manga row whose format is already MANGA does not
        ///     paint the word twice.
        /// </summary>
        public string CategoryChipText
        {
            get
            {
                var category = (Item?.Type ?? string.Empty).Trim().ToUpperInvariant();
                if (category.Length == 0 ||
                    string.Equals(category, FormatChipText, StringComparison.OrdinalIgnoreCase))
                    return string.Empty;
                return category;
            }
        }

        /// <summary>Community score with the star used across the app's poster cards.</summary>
        public string ScoreChipText => string.IsNullOrWhiteSpace(Item?.Payload?.Score)
            ? string.Empty
            : "★ " + Item.Payload.Score;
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

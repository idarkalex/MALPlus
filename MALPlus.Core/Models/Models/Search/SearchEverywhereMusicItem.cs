using MALPlus.XShared.Comm.Search;

namespace MALPlus.Models.Models.Search
{
    public sealed class SearchEverywhereMusicItem : ISearchEverywhereItem
    {
        public ThemeSearchResultItem Theme { get; }

        public SearchEverywhereMusicItem(ThemeSearchResultItem theme)
        {
            Theme = theme;
        }

        public int AnimeId => Theme?.AnimeId ?? 0;
        public string AnimeTitle => Theme?.AnimeTitle ?? string.Empty;
        public string ImgUrl => Theme?.ImgUrl ?? string.Empty;
        public string ThemeType => Theme?.ThemeType ?? string.Empty;
        public string SongText => Theme?.SongText ?? string.Empty;
    }
}

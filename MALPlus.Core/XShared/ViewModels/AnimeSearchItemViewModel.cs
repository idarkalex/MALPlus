using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.XShared.ViewModels
{
    public class AnimeSearchItemViewModel : ViewModelBase , IAnimeData
    {
        public readonly bool AnimeMode;
        private readonly AnimeGeneralDetailsData _item;
        private bool _isAnime;

        public int Id { get; set; }
        public float GlobalScore { get; set; }
        public int AllEpisodes { get; set; }
        public string StartDate { get; set; }
        public string EndDate { get; set; }
        public string Notes { get; set; }
    public string Comment { get; set; }
        public bool IsRewatching { get; set; }
        public string AlaternateTitle { get; }
        public int MyVolumes { get; set; }
        public int AllVolumes { get; set; }
        public AnimePriority Priority { get; set; }
        public int RewatchingCount { get; set; }
        public string Title { get; set; }

        public bool IsAuth { get; set; }

        public string Type { get; set; }
        private string Status { get; }
        //They must be here because reasons (interface reasons)
        public int MyEpisodes { get; set; }
        public float MyScore { get; set; }
        public AnimeStatus MyStatus { get; set; }

        public string MyStatusBindShort => Utils.Utilities.StatusToShortString((int)MyStatus,!_isAnime, IsRewatching);
        public string GlobalScoreBind
        => GlobalScore == 0 ? "N/A" : GlobalScore.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
        public string Synopsis { get; set; }
        public string ImgUrl { get; set; }

        public string WatchedEps => $"{(AnimeMode ? "Episodes" : "Chapters")}: {(AllEpisodes == 0 ? "?" : AllEpisodes.ToString())}";
        public string MyEpisodesBindShort => $"{MyEpisodes}/{(AllEpisodes == 0 ? "?" : AllEpisodes.ToString())}";

        /// <summary>
        ///     Short format label for the blue poster badge. <see cref="Type" /> is the display
        ///     string MAL returns ("Light Novel", "One-shot"), so it goes through the same
        ///     parser the library uses rather than being trusted verbatim.
        /// </summary>
        public string TypeTag
        {
            get
            {
                if (!Settings.ShowFormatTag || string.IsNullOrWhiteSpace(Type))
                    return "";
                var parsed = AnimeMode
                    ? (int) MalTypeParser.ParseAnimeType(Type)
                    : (int) MalTypeParser.ParseMangaType(Type);
                if (parsed == 0) return "";

                if (AnimeMode && Settings.DisplaySeasonWithType && !string.IsNullOrEmpty(_item?.StartDate))
                {
                    var season = Utils.Utilities.SeasonToCapitalLetterWithYear(_item.StartDate);
                    if (!string.IsNullOrEmpty(season))
                        return $"{season} {Type}".Trim();
                }

                return Type;
            }
        }

        /// <summary>
        /// Status and progress only make sense for something the user actually follows. A search
        /// hit that is not on the list has no status and no progress, and the raw values rendered
        /// as the meaningless "N/A" and "0/220" on every result.
        /// </summary>
        public string CardBadgeAccent => IsAuth ? MyStatusBindShort : string.Empty;
        public string CardBadgeAccentColor => Utils.AnimeCardBadge.StatusColor(IsAuth, (int)MyStatus);
        public string CardBadgeMain => IsAuth ? MyEpisodesBindShort : string.Empty;

        /// <summary>
        /// Mean score as the tag under the type.
        /// <para>
        /// This used to be hidden whenever the entry was on the user's list, on the grounds that
        /// the counter pill on the right already carries their status and progress. That left the
        /// score missing from exactly the cards where the right side is busiest, which read as an
        /// inconsistency rather than a decision. The tag sits under the type on the left, so both
        /// fit, and it now shows whenever there is a score to show.
        /// </para>
        /// </summary>
        public string CardScore
        {
            get
            {
                switch (Settings.PosterScoreDisplay)
                {
                    case 1:
                        return (IsAuth && MyScore > 0) ? $"{MyScore:0.#}" : "";
                    case 2:
                        return "";
                    case 0:
                    default:
                        return GlobalScore <= 0 ? string.Empty : GlobalScoreBind;
                }
            }
        }

        public ICommand NavigateDetailsCommand => new RelayCommand(NavigateDetails);

        public AnimeSearchItemViewModel(AnimeGeneralDetailsData data, AnimeListViewModel animeListViewModel,
            bool anime = true)
        {
            _item = data;
            Id = data.Id;
            GlobalScore = data.GlobalScore;
            AllEpisodes = data.AllEpisodes;
            if (!anime)
                AllVolumes = data.AllVolumes;
            Title = data.Title;
            Type = data.Type;
            Status = data.Status;
            Synopsis = data.Synopsis;
            ImgUrl = data.ImgUrl;
            AnimeMode = anime;
            AlaternateTitle = data.AlternateTitle;

            _isAnime = anime;
            var authAnime = animeListViewModel.TryRetrieveAuthenticatedAnimeItemSync(data.Id, anime);
            if (authAnime != null)
            {
                IsAuth = true;
                AllEpisodes = authAnime.AllEpisodes;
                MyEpisodes = authAnime.MyEpisodes;
                MyStatus = authAnime.MyStatus;
                IsRewatching = authAnime.IsRewatching;
            }
        }

        public void RefreshCardDisplayProperties(bool refreshTitle = true)
        {
            if (refreshTitle)
            {
                RaisePropertyChanged(nameof(Title));
            }
            RaisePropertyChanged(nameof(TypeTag));
            RaisePropertyChanged(nameof(CardScore));
            RaisePropertyChanged(nameof(GlobalScoreBind));
            RaisePropertyChanged(nameof(CardBadgeAccentColor));
        }

        public void NavigateDetails()
        {
            if (ViewModelLocator.GeneralMain.CurrentMainPage == PageIndex.PageAnimeDetails && ViewModelLocator.AnimeDetails.Id == Id)
                return;
            ViewModelLocator.GeneralMain
                    .Navigate(PageIndex.PageAnimeDetails,
                        new AnimeDetailsPageNavigationArgs(Id, Title, _item, this,
                            new SearchPageNavigationArgs
                            {
                                Query = ViewModelLocator.SearchPage.PrevQuery,
                                Anime = AnimeMode,
                                DisplayMode = ViewModelLocator.SearchPage.PrevArgs.DisplayMode
                            })
                        {
                            Source = AnimeMode ? PageIndex.PageSearch : PageIndex.PageMangaSearch,
                            AnimeMode = AnimeMode
                        });
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        public string TrailerUrl { get; private set; }
        public bool HasTrailer => !string.IsNullOrEmpty(TrailerUrl);

        public string StartYear
        {
            get
            {
                if (StartDate == AnimeItemViewModel.InvalidStartEndDate || StartDate == "N/A" || string.IsNullOrEmpty(StartDate))
                    return null;
                return StartDate.Contains("-00-00")
                    ? StartDate.Substring(0, 4)
                    : StartDate.Substring(0, Math.Min(4, StartDate.Length));
            }
        }
        //Dates set by the user
        public string MyStartDate
            =>
            (_animeItemReference?.StartDate ?? AnimeItemViewModel.InvalidStartEndDate) == AnimeItemViewModel.InvalidStartEndDate
                ? "Not set"
                : _animeItemReference?.StartDate;

        public string MyEndDate
            => (_animeItemReference?.EndDate ?? AnimeItemViewModel.InvalidStartEndDate) == AnimeItemViewModel.InvalidStartEndDate ? "Not set" : _animeItemReference?.EndDate
            ;

        public AnimeStaffDataViewModels AnimeStaffData
        {
            get { return _animeStaffData; }
            set
            {
                _animeStaffData = value;
                RaisePropertyChanged(() => AnimeStaffData);
            }
        }

        /// <summary>
        /// A bit of magic... wrapping magic
        /// </summary>
        public class AnimeStaffDataViewModels
        {
            public List<AnimeCharacterStaffModelViewModel> AnimeCharacterPairs { get; set; }
            public List<FavouriteViewModel> AnimeStaff { get; set; }

            public class AnimeCharacterStaffModelViewModel
            {
                public FavouriteViewModel AnimeCharacter { get; set; }
                public FavouriteViewModel AnimeStaffPerson { get; set; }
                public List<FavouriteViewModel> VoiceActors { get; set; }

                public AnimeCharacterStaffModelViewModel(AnimeCharacterStaffModel data)
                {
                    AnimeCharacter = new FavouriteViewModel(data.AnimeCharacter);
                    AnimeStaffPerson = new FavouriteViewModel(data.AnimeStaffPerson);
                    VoiceActors = data.VoiceActors?.Select(actor => new FavouriteViewModel(actor)).ToList() ??
                                  new List<FavouriteViewModel>();
                }
            }

            public AnimeStaffDataViewModels(AnimeStaffData data)
            {
                AnimeCharacterPairs =
                    (data.AnimeCharacterPairs ?? new List<AnimeCharacterStaffModel>())
                    .Select(pair => new AnimeCharacterStaffModelViewModel(pair)).ToList();
                AnimeStaff = (data.AnimeStaff ?? new List<AnimeStaffPerson>())
                    .Select(person => new FavouriteViewModel(person)).ToList();
            }

        }

        public List<FavouriteViewModel> MangaCharacterData
        {
            get { return _mangaCharacterData; }
            set
            {
                _mangaCharacterData = value;
                RaisePropertyChanged(() => MangaCharacterData);
            }
        }

        public SmartObservableCollection<AnimeReviewData> Reviews { get; } = new SmartObservableCollection<AnimeReviewData>();

        public SmartObservableCollection<DirectRecommendationData> Recommendations { get; } =
            new SmartObservableCollection<DirectRecommendationData>();

        public SmartObservableCollection<RelatedAnimeData> RelatedAnime { get; } =
            new SmartObservableCollection<RelatedAnimeData>();

        public List<Tuple<string, string>> LeftDetailsRow { get; set; } =
            new List<Tuple<string, string>>();

        public List<Tuple<string, string>> RightDetailsRow { get; set; } =
            new List<Tuple<string, string>>();

        public ObservableCollection<string> LeftGenres { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> RightGenres { get; } = new ObservableCollection<string>();

        public ObservableCollection<Tuple<string, string>> Information { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public ObservableCollection<Tuple<string, string>> Stats { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public ObservableCollection<string> OPs { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> EDs { get; } = new ObservableCollection<string>();

        /// <summary>
        ///     One list for the merged Overview tab: the Information and Stats rows the scrape
        ///     produced, in a deliberate order, with everything the hero already shows removed.
        /// </summary>
        public ObservableCollection<Tuple<string, string>> DetailsRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public SmartObservableCollection<DetailChipViewModel> GenreChips { get; } =
            new SmartObservableCollection<DetailChipViewModel>();

        public SmartObservableCollection<DetailChipViewModel> StudioChips { get; } =
            new SmartObservableCollection<DetailChipViewModel>();

        public bool StudiosVisible => StudioChips.Count > 0;

        public string StudiosSectionTitle => AnimeMode ? "STUDIOS" : "AUTHORS";

        private List<AuthorInfo> _authorDetails = new List<AuthorInfo>();
        private bool _loadingMangaAuthors;
        private bool _mangaAuthorsLoaded;

        public ObservableCollection<MangaAuthorProfile> MangaAuthors { get; } =
            new ObservableCollection<MangaAuthorProfile>();

        public bool HasMangaAuthors => !AnimeMode && (_authorDetails.Count > 0 || MangaAuthors.Count > 0);

        public string StaffTabTitle =>
            AnimeMode ? "Staff" : (_authorDetails.Count == 1 ? "Author" : "Authors");

        public bool LoadingMangaAuthors
        {
            get => _loadingMangaAuthors;
            private set
            {
                if (_loadingMangaAuthors == value) return;
                _loadingMangaAuthors = value;
                RaisePropertyChanged(() => LoadingMangaAuthors);
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
            }
        }

        public bool MangaAuthorsLoaded => _mangaAuthorsLoaded;
        public bool MangaAuthorsEmptyVisible => !AnimeMode && !LoadingMangaAuthors && MangaAuthors.Count == 0;
        public bool MangaAuthorsContentVisible => !AnimeMode && !LoadingMangaAuthors && MangaAuthors.Count > 0;

        public class MangaAuthorProfile
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public string Role { get; set; }
            public bool HasRole => !string.IsNullOrWhiteSpace(Role);
            public string ImgUrl { get; set; }
            public string Bio { get; set; }
            public bool HasBio => !string.IsNullOrWhiteSpace(Bio);
            public List<AnimeLightEntry> Works { get; set; } = new List<AnimeLightEntry>();
            public bool HasWorks => Works.Count > 0;
        }

        public ObservableCollection<Tuple<string, string>> UserDateRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public bool UserDatesVisible => !AddAnimeVisibility && UserDateRows.Count > 0;

        public SmartObservableCollection<AnimeExternalLink> LinkChips { get; } =
            new SmartObservableCollection<AnimeExternalLink>();

        public SmartObservableCollection<Tuple<string, string>> AltTitleRows { get; } =
            new SmartObservableCollection<Tuple<string, string>>();

        public string ProducersText { get; private set; } = "";
        public string StreamingText { get; private set; } = "";

        private const int MoreInfoCollapsedLines = 2;
        private const int MoreInfoCollapseThreshold = 80;
        private string _moreInfoText = "";
        private bool _moreInfoExpandedFlag;

        public string MoreInfoText
        {
            get => _moreInfoText;
            private set => _moreInfoText = value ?? "";
        }

        public string MoreInfoFullText => MoreInfoText;

        public bool MoreInfoVisible => !string.IsNullOrWhiteSpace(MoreInfoText);

        private static bool ShouldShowMoreInfoToggle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (text.Length > MoreInfoCollapseThreshold)
                return true;

            var lines = text.Split('\n');
            if (lines.Length > MoreInfoCollapsedLines)
                return true;

            int estimatedLines = 0;
            foreach (var line in lines)
            {
                estimatedLines += Math.Max(1, (int)Math.Ceiling(line.Length / 40.0));
                if (estimatedLines > MoreInfoCollapsedLines)
                    return true;
            }

            return false;
        }

        public bool MoreInfoHasMore => ShouldShowMoreInfoToggle(MoreInfoText);
        public bool MoreInfoExpanded => _moreInfoExpandedFlag;

        /// <summary>Two lines of note until the reader asks for the rest of it.</summary>
        public int MoreInfoMaxLines => MoreInfoExpanded ? int.MaxValue : MoreInfoCollapsedLines;
        public string MoreInfoToggleText => MoreInfoExpanded ? "Show less" : "Show more";
        public bool MoreInfoToggleVisible => MoreInfoHasMore;

        public void SetMoreInfoExpanded()
        {
            if (!MoreInfoHasMore)
                return;
            _moreInfoExpandedFlag = !_moreInfoExpandedFlag;
            RaisePropertyChanged(() => MoreInfoExpanded);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
        }
        public bool LinksVisible => LinkChips.Count > 0;
        public bool AltTitlesVisible => AltTitleRows.Count > 0;
        public bool ProducersVisible => !string.IsNullOrWhiteSpace(ProducersText);
        public bool GenresVisible => GenreChips.Count > 0;

        /// <summary>
        ///     The OP/ED tab hides itself entirely for manga and for entries with no themes, rather
        ///     than showing an empty tab. Both properties are raised whenever the lists are refilled.
        /// </summary>
        public bool OpEdVisible => AnimeMode && (OPs.Count > 0 || EDs.Count > 0);
        public bool OpsVisible => AnimeMode && OPs.Count > 0;
        public bool EdsVisible => AnimeMode && EDs.Count > 0;
        public bool OpEdEmptyVisible => AnimeMode && OPs.Count == 0 && EDs.Count == 0;

        /// <summary>
        ///     Rank, popularity, members and favourites. They used to be four cards at 18sp, which
        ///     is the most space on the page given to the least actionable numbers; four plain rows
        ///     say the same thing in a fraction of the space.
        /// </summary>
        public ObservableCollection<Tuple<string, string>> MalStatRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public bool MalStatsVisible => MalStatRows.Count > 0;

private static string FormatCompact(int value)
        {
            if (value >= 1000000)
                return (value / 1000000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "M";
            if (value >= 1000)
                return (value / 1000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "K";
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Recovers a number out of a scraped label such as "#1,204" or "1.2M". Used only for the
        ///     MAL stats rows when the structured payload had no value and the text scrape did.
        /// </summary>
        private static int ParseLeadingNumber(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return 0;
            var digits = new string(text.Where(c => char.IsDigit(c) || c == '.').ToArray());
            if (string.IsNullOrEmpty(digits) || !double.TryParse(digits, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                return 0;
            if (text.IndexOf('M') >= 0 || text.IndexOf('m') >= 0) return (int)(value * 1000000);
            if (text.IndexOf('K') >= 0 || text.IndexOf('k') >= 0) return (int)(value * 1000);
            return (int)value;
        }
    }
}

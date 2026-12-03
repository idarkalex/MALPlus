using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Notifications;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        #region Properties

        public string MyEpisodesBind => $"{MyEpisodes}/{AllEpisodesBind}";

/// <summary>
        ///     Total of episodes or chapters, or "?" when MAL does not track one. AllEpisodes already
        ///     carries the official num_episodes/num_chapters (see ExtractData), and long running shows
        ///     like One Piece simply have none there, so guessing is not an option: the episode list
        ///     stores MAL database ids rather than episode numbers, and the schedule feed carries no
        ///     episode list at all for them.
        /// </summary>
        public string AllEpisodesBind => AllEpisodes > 0 ? AllEpisodes.ToString() : "?";

        public bool ShowHeroEpisodesChip => AnimeMode && !string.Equals(Type, "Movie", StringComparison.OrdinalIgnoreCase);

        public string HeroEpisodesChipBind => AllEpisodes == 1 ? "1 EP" : $"{AllEpisodesBind} EPS";

        /// <summary>
        ///     The hero stepper is always on. It used to be bound to the inverse of
        ///     <c>AddAnimeVisibility</c>, so an entry that was not on the list showed no counter at
        ///     all and the only route to "watched 1" was adding the entry first. At zero it now reads
        ///     "Not on list" and the plus button is what starts the entry.
        /// </summary>
        public bool IsEpisodeStepperVisible => true;

/// <summary>
    ///     What the counter in the hero reads.
    /// </summary>
    /// <remarks>
    ///     Always the count, including off the list, where it is a plain 0/12. It used to read "Not
    ///     on list" there, and that was worse than the alternative for two reasons: the pill is the
    ///     one control that is always visible, so saying it is off the list twice went against having
    ///     a status field already saying so, and a 0 is the honest reading of an entry the user has
    ///     not started. The plus next to it is what changes it.
    /// </remarks>
    public string MyEpisodesStepperBind => MyEpisodesBind;

        /// <summary>
        ///     Fraction of the series watched or read, from 0 to 1. Zero when MAL does not know a
        ///     total, because a line with no denominator would be a guess.
        /// </summary>
        public double HeroProgressFraction
        {
            get
            {
                if (AllEpisodes <= 0 || MyEpisodes <= 0)
                    return 0;
                return Math.Min(1.0, (double)MyEpisodes / AllEpisodes);
            }
        }

        /// <summary>
        ///     True only while the entry is in progress: started, not finished, and with a known
        ///     total. Movies and entries nobody has started have no line to draw.
        /// </summary>
        public bool IsHeroProgressVisible
        {
            get
            {
                if (AllEpisodes <= 0 || MyEpisodes <= 0 || MyEpisodes >= AllEpisodes)
                    return false;
                return MyStatus == AnimeStatus.Watching
                       || MyStatus == AnimeStatus.OnHold
                       || MyStatus == AnimeStatus.Dropped;
            }
        }

        /// <summary>
        ///     The plus button doubles as "start this entry" while it is off the list.
        /// </summary>
        public bool IsStepperStartCommand => AddAnimeVisibility;

        public int MyEpisodes
        {
            get { return _animeItemReference?.MyEpisodes ?? 0; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyEpisodes = value;
                RaisePropertyChanged(() => MyEpisodes);
                RaisePropertyChanged(() => MyEpisodesBind);
                // The hero stepper is bound to MyEpisodesStepperBind and not to MyEpisodesBind, so
                // notifying only the latter left the pill frozen on whatever it was showing when the
                // entry opened, which is the previous anime's count. It is computed from the same two
                // things, so it has to be told about both of them changing.
                RaisePropertyChanged(() => MyEpisodesStepperBind);
                RaisePropertyChanged(() => IsIncrementButtonEnabled);
                RaisePropertyChanged(() => IsDecrementButtonEnabled);
                RaisePropertyChanged(() => HeroProgressFraction);
                RaisePropertyChanged(() => IsHeroProgressVisible);
            }
        }

        /// <summary>
        ///     What the hero's STATUS field reads.
        /// </summary>
        /// <remarks>
        ///     Off the list it says so, rather than falling through to the enum. With no entry
        ///     behind it, <see cref="MyStatus" /> answers AllOrAiring, which is the filter meaning of
        ///     "All" and printed as such next to STATUS on an entry nobody follows. An entry just
        ///     deleted reads the same way, which is the point: removing it leaves nothing behind to
        ///     say anything else.
        /// </remarks>
        public string MyStatusBind => AddAnimeVisibility
            ? "Not on list"
            : Utils.Utilities.StatusToString((int)MyStatus, !AnimeMode, IsRewatching);

        public string StatusDisplayBind => MyStatusBind;

        public AnimeStatus MyStatus
        {
            get { return _animeItemReference?.MyStatus ?? AnimeStatus.AllOrAiring; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyStatus = value;
                RaisePropertyChanged(() => MyStatus);
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => IsRewatchingButtonVisibility);
                RaisePropertyChanged(() => IsIncrementButtonEnabled);
                RaisePropertyChanged(() => IsDecrementButtonEnabled);
                RaisePropertyChanged(() => HeroProgressFraction);
                RaisePropertyChanged(() => IsHeroProgressVisible);
            }
        }

        public string MyScoreBind
            =>
                MyScore == 0
                    ? "Unranked"
                    : $"{MyScore.ToString(Settings.SelectedApiType == ApiType.Mal ? "N0" : "N1", System.Globalization.CultureInfo.InvariantCulture)}/{(Settings.SelectedApiType == ApiType.Mal ? "10" : "5")}";

        public bool IsMyScoreSet => MyScore != 0;

        public float MyScore
        {
            get { return _animeItemReference?.MyScore ?? 0; }
            set
            {
                _animeItemReference.MyScore = value;
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
            }
        }

        public string MyVolumesBind => $"{MyVolumes}/{(AllVolumes == 0 ? "?" : AllVolumes.ToString())}";

        public int MyVolumes
        {
            get { return _animeItemReference?.MyVolumes ?? 0; }
            set
            {
                _animeItemReference.MyVolumes = value;
                RaisePropertyChanged(() => MyVolumesBind);
            }
        }

        private ObservableCollection<string> _myTags;

        public ObservableCollection<string> MyTags
        {
            get { return _myTags; }
            set
            {
                _myTags = value;
                RaisePropertyChanged(() => MyTags);
            }
        }

        private string _status1Label = "Watching";

        public string Status1Label
        {
            get { return _status1Label; }
            set
            {
                _status1Label = value;
                RaisePropertyChanged(() => Status1Label);
            }
        }

        private string _status5Label = "Plan to watch";

        public string Status5Label
        {
            get { return _status5Label; }
            set
            {
                _status5Label = value;
                RaisePropertyChanged(() => Status5Label);
            }
        }

        private string _watchedEpsLabel = "Watched episodes";

        public string WatchedEpsLabel
        {
            get { return _watchedEpsLabel; }
            set
            {
                _watchedEpsLabel = value;
                RaisePropertyChanged(() => WatchedEpsLabel);
            }
        }

        private string _updateEpsUpperLabel = "Watched episodes";

        public string UpdateEpsUpperLabel
        {
            get { return _updateEpsUpperLabel; }
            set
            {
                _updateEpsUpperLabel = value;
                RaisePropertyChanged(() => UpdateEpsUpperLabel);
            }
        }

        private bool _loadingUpdate;

        public bool LoadingUpdate
        {
            get { return _loadingUpdate; }
            set
            {
                _loadingUpdate = value;
                RaisePropertyChanged(() => LoadingUpdate);
            }
        }

        private string _synopsis;

        public string Synopsis
        {
            get { return _synopsis; }
            set
            {
                _synopsis = value;
                _synopsisExpanded = false;
                RaisePropertyChanged(() => Synopsis);
                RaiseSynopsisToggle();
            }
        }

        /// <summary>
        ///     Four lines of synopsis, then a Show more. A MAL synopsis is three paragraphs of
        ///     MAL Rewrite prose for a long show and five for a short one, so printing all of it
        ///     pushes everything else on the page under a wall of text. The label keeps the WHOLE
        ///     synopsis and only caps MaxLines, so the app does the ellipsis and the expanded state
        ///     is the same text with no truncation artefacts.
        /// </summary>
        private const int SynopsisCollapsedLines = 4;

        /// <summary>
        ///     Roughly what four lines hold at 13px on a phone (~40 chars per line).
        ///     Also accounts for newlines and multi-line wrapping so shorter synopses
        ///     with line breaks or 4+ visual lines still reveal the Show more toggle.
        /// </summary>
        private const int SynopsisCollapseThreshold = 160;

        private static bool ShouldShowSynopsisToggle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (text.Length > SynopsisCollapseThreshold)
                return true;

            var lines = text.Split('\n');
            if (lines.Length > SynopsisCollapsedLines)
                return true;

            int estimatedLines = 0;
            foreach (var line in lines)
            {
                estimatedLines += Math.Max(1, (int)Math.Ceiling(line.Length / 40.0));
                if (estimatedLines > SynopsisCollapsedLines)
                    return true;
            }

            return false;
        }

        private bool _synopsisExpanded;

        public bool SynopsisExpanded => _synopsisExpanded;
        public int SynopsisMaxLines => _synopsisExpanded ? int.MaxValue : SynopsisCollapsedLines;
        public string SynopsisToggleText => _synopsisExpanded ? "Show less" : "Show more";
        public bool SynopsisToggleVisible => ShouldShowSynopsisToggle(_synopsis);

        public void SetSynopsisExpanded()
        {
            _synopsisExpanded = !_synopsisExpanded;
            RaiseSynopsisToggle();
        }

        private void RaiseSynopsisToggle()
        {
            RaisePropertyChanged(() => SynopsisExpanded);
            RaisePropertyChanged(() => SynopsisMaxLines);
            RaisePropertyChanged(() => SynopsisToggleText);
            RaisePropertyChanged(() => SynopsisToggleVisible);
        }

        public float GlobalScore
        {
            get { return _globalScore; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.GlobalScore = value;
                _globalScore = value;
                RaisePropertyChanged(() => GlobalScore);
                RaisePropertyChanged(() => GlobalScoreBind);
            }
        }

        public string GlobalScoreBind
            => GlobalScore == 0 ? "—" : GlobalScore.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

        private bool _loadingGlobal;

        public bool LoadingGlobal
        {
            get { return _loadingGlobal; }
            set
            {
                _loadingGlobal = value;
                RaisePropertyChanged(() => LoadingGlobal);
            }
        }

        public bool MalApiSpecificControlsVisibility
            => Settings.SelectedApiType == ApiType.Mal ? true : false;


        private bool _loadingDetails = false;

        public bool LoadingDetails
        {
            get { return _loadingDetails; }
            set
            {
                _loadingDetails = value;
                RaisePropertyChanged(() => LoadingDetails);
            }
        }

        private bool _loadingEpisodes = false;

        public bool LoadingEpisodes
        {
            get { return _loadingEpisodes; }
            set
            {
                _loadingEpisodes = value;
                RaisePropertyChanged(() => LoadingEpisodes);
            }
        }

        private bool _loadingReviews = false;

        public bool LoadingReviews
        {
            get { return _loadingReviews; }
            set
            {
                _loadingReviews = value;
                RaisePropertyChanged(() => LoadingReviews);
            }
        }

        private bool _loadingRelated = false;

        public bool LoadingRelated
        {
            get { return _loadingRelated; }
            set
            {
                _loadingRelated = value;
                RaisePropertyChanged(() => LoadingRelated);
            }
        }

        private bool _loadingHummingbirdImage = false;

        public bool LoadingHummingbirdImage
        {
            get { return _loadingHummingbirdImage; }
            set
            {
                _loadingHummingbirdImage = value;
                RaisePropertyChanged(() => LoadingHummingbirdImage);
            }
        }

        private bool _loadingRecommendations = false;

        public bool LoadingRecommendations
        {
            get { return _loadingRecommendations; }
            set
            {
                _loadingRecommendations = value;
                RaisePropertyChanged(() => LoadingRecommendations);
            }
        }

        private bool _detailedDataVisibility;

        public bool DetailedDataVisibility
        {
            get { return _detailedDataVisibility; }
            set
            {
                _detailedDataVisibility = value;
                RaisePropertyChanged(() => DetailedDataVisibility);
            }
        }

        private bool _detailsAvailable;

        public bool DetailsAvailable
        {
            get { return _detailsAvailable; }
            private set
            {
                _detailsAvailable = value;
                RaisePropertyChanged(() => DetailsAvailable);
            }
        }

        private bool _charactersGridVisibility = false;

        public bool CharactersGridVisibility
        {
            get { return _charactersGridVisibility; }
            set
            {
                _charactersGridVisibility = value;
                RaisePropertyChanged(() => CharactersGridVisibility);
            }
        }

        private bool _mangaCharacterGridVisibility = false;

        public bool MangaCharacterGridVisibility
        {
            get { return _mangaCharacterGridVisibility; }
            set
            {
                _mangaCharacterGridVisibility = value;
                RaisePropertyChanged(() => MangaCharacterGridVisibility);
            }
        }

        private bool _loadingCharactersVisibility = false;

        public bool LoadingCharactersVisibility
        {
            get { return _loadingCharactersVisibility; }
            set
            {
                _loadingCharactersVisibility = value;
                RaisePropertyChanged(() => LoadingCharactersVisibility);
            }
        }

        private bool _loadCharactersButtonVisibility;

        public bool LoadCharactersButtonVisibility
        {
            get { return _loadCharactersButtonVisibility; }
            set
            {
                _loadCharactersButtonVisibility = value;
                RaisePropertyChanged(() => LoadCharactersButtonVisibility);
            }
        }


        private bool _loadingVideosVisibility = false;

        public bool LoadingVideosVisibility
        {
            get { return _loadingVideosVisibility; }
            set
            {
                _loadingVideosVisibility = value;
                RaisePropertyChanged(() => LoadingVideosVisibility);
            }
        }

        private bool _noVideosNoticeVisibility ;

        public bool NoVideosNoticeVisibility
        {
            get { return _noVideosNoticeVisibility; }
            set
            {
                _noVideosNoticeVisibility = value;
                RaisePropertyChanged(() => NoVideosNoticeVisibility);
            }
        }


        public bool ReviewsListViewVisibility
            => Settings.DetailsListReviewsView ? true : false;

        public bool RecomsListViewVisibility
            => Settings.DetailsListRecomsView ? true : false;

        private DateTimeOffset _startDateTimeOffset; //= DateTimeOffset.Parse("2015-09-10");
        public bool StartDateValid;

        public DateTimeOffset StartDateTimeOffset
        {
            get { return _startDateTimeOffset; }
            set
            {
                _startDateTimeOffset = value;
                _animeItemReference.StartDate = value.ToString("yyyy-MM-dd");
                StartDateValid = true;
                LaunchUpdate();
                RaisePropertyChanged(() => StartDateTimeOffset);
                RaisePropertyChanged(() => MyStartDate);
                UpdateUserDatesInDetailsRows();
            }
        }

        private DateTimeOffset _endDateTimeOffset;
        public bool EndDateValid;

        public DateTimeOffset EndDateTimeOffset
        {
            get { return _endDateTimeOffset; }
            set
            {
                _endDateTimeOffset = value;
                _animeItemReference.EndDate = value.ToString("yyyy-MM-dd");
                EndDateValid = true;
                LaunchUpdate();
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
                UpdateUserDatesInDetailsRows();
            }
        }

        private string _watchedEpsInput;

        public string WatchedEpsInput
        {
            get { return _watchedEpsInput; }
            set
            {
                _watchedEpsInput = value;
                RaisePropertyChanged(() => WatchedEpsInput);
            }
        }

        private string _readVolumesInput;

        public string ReadVolumesInput
        {
            get { return _readVolumesInput; }
            set
            {
                _readVolumesInput = value;
                RaisePropertyChanged(() => ReadVolumesInput);
            }
        }

        private string _newTagInput;

        public string NewTagInput
        {
            get { return _newTagInput; }
            set
            {
                _newTagInput = value;
                RaisePropertyChanged(() => NewTagInput);
            }
        }

        private bool _watchedEpsInputNoticeVisibility;

        public bool WatchedEpsInputNoticeVisibility
        {
            get { return _watchedEpsInputNoticeVisibility; }
            set
            {
                _watchedEpsInputNoticeVisibility = value;
                RaisePropertyChanged(() => WatchedEpsInputNoticeVisibility);
            }
        }

        private bool _myDetailsVisibility;

        public bool MyDetailsVisibility
        {
            get { return _myDetailsVisibility; }
            set
            {
                _myDetailsVisibility = value;
                RaisePropertyChanged(() => MyDetailsVisibility);
            }
        }

        private bool _addAnimeVisibility;

        public bool AddAnimeVisibility
        {
            get { return _addAnimeVisibility; }
set
                {
                    _addAnimeVisibility = value;
                    RaisePropertyChanged(() => AddAnimeVisibility);
                    // The stepper reads one of two strings depending on this flag, so it has to be told when
                    // the flag turns over: coming back from adding an entry to the list was the other half of
                    // the pill showing whatever the previous entry said.
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                    // MyStatusBind reads this flag too, and the hero's STATUS field is bound to it.
                    // Adding or removing an entry has to redraw that word too, not only the counter.
                    RaisePropertyChanged(() => MyStatusBind);
                    RaisePropertyChanged(() => StatusDisplayBind);
                }
        }

        private ICommand _saveImageCommand;

        public ICommand SaveImageCommand
        {
            get
            {
                return _saveImageCommand ??
                       (_saveImageCommand =
                           new RelayCommand<string>(
                               opt =>
                               {
                                   ResourceLocator.ImageDownloaderService.DownloadImage(_imgUrl, Title,true);
                               }));
            }
        }

        private ICommand _changeStatusCommand;

        public ICommand ChangeStatusCommand
            => _changeStatusCommand ?? (_changeStatusCommand = new RelayCommand<string>(s => ChangeStatus((AnimeStatus)Utils.Utilities.StatusToInt(s))));

        private ICommand _navigateCharacterDetailsCommand;

        public ICommand NavigateCharacterDetailsCommand
            => _navigateCharacterDetailsCommand ?? (_navigateCharacterDetailsCommand = new RelayCommand<AnimeCharacter>(
                character =>
                {
                    if (PrevArgs == null || !int.TryParse(character?.Id, out var characterId) || characterId <= 0)
                        return;
                    PrevArgs.SourceTabIndex = DetailsPivotSelectedIndex;
                    ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageCharacterDetails, new CharacterDetailsNavigationArgs { Id = characterId });
                }));

        private ICommand _navigateStaffDetailsCommand;

        public ICommand NavigateStaffDetailsCommand
            => _navigateStaffDetailsCommand ?? (_navigateStaffDetailsCommand = new RelayCommand<AnimeStaffPerson>(
                person =>
                {
                    if(person.IsUnknown)
                        return;
                    if (PrevArgs == null || !int.TryParse(person?.Id, out var personId) || personId <= 0)
                        return;
                    PrevArgs.SourceTabIndex = DetailsPivotSelectedIndex;
                    ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageStaffDetails, new StaffDetailsNaviagtionArgs { Id = personId });
                }));


        private ICommand _navigateForumBoardCommand;

        public ICommand NavigateForumBoardCommand
            =>
                _navigateForumBoardCommand ??
                (_navigateForumBoardCommand =
                    new RelayCommand(
                        () =>
                        {
                            //Hooray c# 7!
                            (PageIndex index, object arg) backNavArgs = default((PageIndex index, object arg));                            if (ViewModelLocator.Mobile)
                                ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                            else
                                backNavArgs =
                                (index: ViewModelLocator.GeneralMain.CurrentMainPageKind.Value,
                                 arg: ViewModelLocator.GeneralMain.CurrentMainPageKind.Value == PageIndex.PageAnimeList
                                    ? ViewModelLocator.GeneralMain.GetCurrentListOrderParams()
                                    : ViewModelLocator.GeneralMain.LastNavArgs);

                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageForumIndex,
                                new ForumsBoardNavigationArgs(Id, Title, AnimeMode));
                            if (!ViewModelLocator.Mobile)
                            {
                                //Register back nav to whetever place we are currently in
                                ViewModelLocator.NavMgr.RegisterUnmonitoredMainBackNav(backNavArgs.Item1, backNavArgs.Item2);
                            }
                        }));

        private RelayCommand<AnimeEpisode> _navigateEpDiscussionCommand;

        public RelayCommand<AnimeEpisode> NavigateEpDiscussionCommand
            =>
                _navigateEpDiscussionCommand ??
                (_navigateEpDiscussionCommand =
                    new RelayCommand<AnimeEpisode>(ep =>
                        {
                            //Hooray c# 7!
                            (PageIndex index, object arg) backNavArgs = default((PageIndex index, object arg));                            if (ViewModelLocator.Mobile)
                                ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                            else
                                backNavArgs =
                                (index: ViewModelLocator.GeneralMain.CurrentMainPageKind.Value,
                                 arg: ViewModelLocator.GeneralMain.CurrentMainPageKind.Value == PageIndex.PageAnimeList
                                    ? ViewModelLocator.GeneralMain.GetCurrentListOrderParams()
                                    : ViewModelLocator.GeneralMain.LastNavArgs);

                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageForumIndex,
                                new ForumsTopicNavigationArgs(AnimeMode ? TopicType.Anime : TopicType.Manga,
                                    ep.ForumUrl.Split('=').Last(), null, 1));
                            if (!ViewModelLocator.Mobile)
                            {
                                //Register back nav to whetever place we are currently in
                                ViewModelLocator.NavMgr.RegisterUnmonitoredMainBackNav(backNavArgs.Item1, backNavArgs.Item2);
                            }
                        }));

        private ICommand _toggleFavouriteCommand;

        public ICommand ToggleFavouriteCommand
            => _toggleFavouriteCommand ?? (_toggleFavouriteCommand = new RelayCommand(async () =>
            {
                IsFavouriteButtonEnabled = false;
                IsFavourite = !IsFavourite;
                if (IsFavourite)
                    await
                        FavouritesManager.AddFavourite(AnimeMode ? FavouriteType.Anime : FavouriteType.Manga,
                            Id.ToString());
                else
                    await
                        FavouritesManager.RemoveFavourite(AnimeMode ? FavouriteType.Anime : FavouriteType.Manga,
                            Id.ToString());
                var reference = _animeItemReference as AnimeItemViewModel;
                if (reference != null)
                    reference.IsFavouriteVisibility = IsFavourite ? true : false;
                IsFavouriteButtonEnabled = true;
            }));

        private ICommand _removeTagCommand;

        public ICommand RemoveTagCommand => _removeTagCommand ?? (_removeTagCommand = new RelayCommand<object>(o =>
        {
            MyTags.Remove(o as string);
            _animeItemReference.Notes = MyTags.Aggregate("", (s, s1) => s += s1 + ",");
            ChangeNotes();
        }));

        private ICommand _addTagCommand;

        public ICommand AddTagCommand => _addTagCommand ?? (_addTagCommand = new RelayCommand(() =>
        {
            if(string.IsNullOrEmpty(NewTagInput))
                return;
            var sanitizedInput = NewTagInput.Trim(',');
            foreach (var input in sanitizedInput.Split(','))
            {
                if (!MyTags.Any(t => string.Equals(input, t, StringComparison.CurrentCultureIgnoreCase)) &&
                    MyTags.Count < 10)
                {
                    MyTags.Add(input);
                    _animeItemReference.Notes += "," + input;
                    ChangeNotes();
                    if (
                        !ViewModelLocator.GeneralMain.SearchHints.Any(
                            t => string.Equals(input, t, StringComparison.CurrentCultureIgnoreCase)))
                        ViewModelLocator.GeneralMain.SearchHints.Add(input); // add to hints
                }
            }

            NewTagInput = "";
        }));

        private ICommand _resetStartDateCommand;

        public ICommand ResetStartDateCommand
        {
            get
            {
                return _resetStartDateCommand ?? (_resetStartDateCommand = new RelayCommand(() =>
                {
                    StartDateValid = false;
                    _animeItemReference.StartDate = AnimeItemViewModel.InvalidStartEndDate;
                    RaisePropertyChanged(() => MyStartDate);
                    LaunchUpdate();
                    UpdateUserDatesInDetailsRows();
                }));
            }
        }

        private ICommand _resetEndDateCommand;

        public ICommand ResetEndDateCommand
        {
            get
            {
                return _resetEndDateCommand ?? (_resetEndDateCommand = new RelayCommand(() =>
                {
                    EndDateValid = false;
                    _animeItemReference.EndDate = AnimeItemViewModel.InvalidStartEndDate;
                    RaisePropertyChanged(() => MyEndDate);
                    LaunchUpdate();
                    UpdateUserDatesInDetailsRows();
                }));
            }
        }

        private ICommand _navigateDetailsCommand;

        public ICommand NavigateDetailsCommand => _navigateDetailsCommand ?? (_navigateDetailsCommand =
                                                      new RelayCommand<IDetailsPageArgs>(NavigateDetails));

        private ICommand _changeScoreCommand;

        public ICommand ChangeScoreCommand
            => _changeScoreCommand ?? (_changeScoreCommand = new RelayCommand<string>(str => ChangeScore(int.Parse(str))));

        private ICommand _changeWatchedCommand;

        public ICommand ChangeWatchedCommand
            => _changeWatchedCommand ?? (_changeWatchedCommand = new RelayCommand(ChangeWatchedEps));

        private ICommand _changeVolumesCommand;

        public ICommand ChangeVolumesCommand
            => _changeVolumesCommand ?? (_changeVolumesCommand = new RelayCommand(ChangeReadVolumes));

        private ICommand _addAnimeCommand;

        public ICommand AddAnimeCommand => _addAnimeCommand ?? (_addAnimeCommand = new RelayCommand(AddAnime));

        private ICommand _removeAnimeCommand;

        public ICommand RemoveAnimeCommand
            => _removeAnimeCommand ?? (_removeAnimeCommand = new RelayCommand(RemoveAnime));

        private ICommand _openInMalCommand;

        public ICommand OpenInMalCommand => _openInMalCommand ?? (_openInMalCommand = new RelayCommand(OpenMalPage));

        private ICommand _loadCharactersCommand;

        public ICommand LoadCharactersCommand
            => _loadCharactersCommand ?? (_loadCharactersCommand = new RelayCommand(() => LoadCharacters()));

        private ICommand _loadVideosCommand;

        public ICommand LoadVideosCommand
            => _loadVideosCommand ?? (_loadVideosCommand = new RelayCommand(() => LoadVideos()));

        private ICommand _openVideoCommand;

        public ICommand OpenVideoCommand
            => _openVideoCommand ?? (_openVideoCommand = new RelayCommand<AnimeVideoData>(async data =>
               {
                   LoadingVideosVisibility = true;
                   await Task.Delay(1);
                   await OpenVideo(data);
                   LoadingVideosVisibility = false;
               }));

        private ICommand _navigateWallpapersPage;

        public ICommand NavigateWallpapersPage
            => _navigateWallpapersPage ?? (_navigateWallpapersPage = new RelayCommand(() =>
               {
                   ViewModelLocator.GeneralMain.Navigate(PageIndex.PageWallpapers,new WallpaperPageNavigationArgs {Query = _animeItemReference.Title});
               }));

        private ICommand _setRewatchingCountCommand;

        public ICommand SetRewatchingCountCommand
            => _setRewatchingCountCommand ?? (_setRewatchingCountCommand = new RelayCommand<int>(ChangeRewatchingCount));

        private ICommand _copyToClipboardCommand;

        public ICommand CopyToClipboardCommand
        {
            get
            {
                return _copyToClipboardCommand ?? (_copyToClipboardCommand = new RelayCommand(() =>
                {
                    if (Settings.SelectedApiType == ApiType.Mal)
                    {
                        _clipboardProvider.SetText($"https://myanimelist.net/{(AnimeMode ? "anime" : "manga")}/{Id}");
                    }
                    else
                    {
                        _clipboardProvider.SetText($"https://hummingbird.me/{(AnimeMode ? "anime" : "manga")}/{Id}");
                    }
                }));
            }
        }

        private ICommand _copyToTitleClipboardCommand;

        public ICommand CopyTitleToClipboardCommand
        {
            get
            {
                return _copyToTitleClipboardCommand ?? (_copyToTitleClipboardCommand = new RelayCommand(() =>
                {
                    _clipboardProvider.SetText(Title);
                }));
            }
        }

        private ICommand _toggleAirNotificationsCommand;

        public ICommand ToggleAirNotificationsCommand =>
            _toggleAirNotificationsCommand ?? (_toggleAirNotificationsCommand = new RelayCommand(async () =>
            {
                if (AreAirNotificationsEnabled)
                {
                    AreAirNotificationsEnabled = false;
                    _airingNotificationsAdapter.RemoveToasts(Id.ToString());
                }
                else
                {
                    AreAirNotificationsEnabled = true;
                    var vm = (_animeItemReference as AnimeItemViewModel);
                    _airingNotificationsAdapter.ScheduleToast(new AiringShowNotificationEntry
                    {
                        EpisodeCount = AllEpisodes,
                        Id = Id.ToString(),
                        ImageUrl = DetailImage,
                        Title = Title
                    });
                }
            }));

        private string _detailImage;

        public string DetailImage
        {
            get { return _detailImage; }
            set
            {
                _detailImage = value;
                RaisePropertyChanged(() => DetailImage);
            }
        }

        public bool AiringNotificationsButtonVisibility
        {
            get { return _airingNotificationsButtonVisibility; }
            set
            {
                _airingNotificationsButtonVisibility = value;
                RaisePropertyChanged();
            }
        }

        private string _hummingbirdImage;

        public string HummingbirdImage
        {
            get { return _hummingbirdImage; }
            set
            {
                _hummingbirdImage = value;
                RaisePropertyChanged(() => HummingbirdImage);
            }
        }

        private bool _noEpisodesDataVisibility;

        public bool NoEpisodesDataVisibility
        {
            get { return _noEpisodesDataVisibility; }
            set
            {
                _noEpisodesDataVisibility = value;
                RaisePropertyChanged(() => NoEpisodesDataVisibility);
            }
        }


        public bool AreAirNotificationsEnabled
        {
            get { return _areAirNotificationsEnabled; }
            set
            {
                _areAirNotificationsEnabled = value;
                RaisePropertyChanged();
            }
        }

        private bool _alternateImageUnavailableNoticeVisibility;

        public bool AlternateImageUnavailableNoticeVisibility
        {
            get { return _alternateImageUnavailableNoticeVisibility; }
            set
            {
                _alternateImageUnavailableNoticeVisibility = value;
                RaisePropertyChanged(() => AlternateImageUnavailableNoticeVisibility);
            }
        }

        private bool _noEDsDataVisibility;

        public bool NoEDsDataVisibility
        {
            get { return _noEDsDataVisibility; }
            set
            {
                _noEDsDataVisibility = value;
                RaisePropertyChanged(() => NoEDsDataVisibility);
            }
        }

        private bool _noOPsDataVisibility;

        public bool NoOPsDataVisibility
        {
            get { return _noOPsDataVisibility; }
            set
            {
                _noOPsDataVisibility = value;
                RaisePropertyChanged(() => NoOPsDataVisibility);
            }
        }

        private bool _noGenresDataVisibility;

        public bool NoGenresDataVisibility
        {
            get { return _noGenresDataVisibility; }
            set
            {
                _noGenresDataVisibility = value;
                RaisePropertyChanged(() => NoGenresDataVisibility);
            }
        }

        private bool _annSourceButtonVisibility;

        public bool AnnSourceButtonVisibility
        {
            get { return _annSourceButtonVisibility; }
            set
            {
                _annSourceButtonVisibility = value;
                RaisePropertyChanged(() => AnnSourceButtonVisibility);
            }
        }

        public bool IsRewatching
        {
            get { return _animeItemReference?.IsRewatching ?? false; }
            set
            {
                if(value == _animeItemReference.IsRewatching)
                    return;
                _animeItemReference.IsRewatching = value;
                RaisePropertyChanged(() => IsRewatching);
                RaisePropertyChanged(() => MyStatus);
                RaisePropertyChanged(() => MyStatusBind);

                ChangeRewatching(value);
            }
        }

        public bool IsRewatchingButtonVisibility => _animeItemReference?.MyStatus == AnimeStatus.Completed;

        private bool _isRewatchingButtonEnabled = true;

        public bool IsRewatchingButtonEnabled
        {
            get { return _isRewatchingButtonEnabled; }
            set
            {
                _isRewatchingButtonEnabled = value;
                RaisePropertyChanged(() => IsRewatchingButtonEnabled);
            }
        }

        private int _detailsPivotSelectedIndex;

        public int DetailsPivotSelectedIndex
        {
            get { return _detailsPivotSelectedIndex; }
            set
            {
                _detailsPivotSelectedIndex = value;
                RaisePropertyChanged(() => DetailsPivotSelectedIndex);
            }
        }

        private bool _noReviewsDataNoticeVisibility = false;

        public bool NoReviewsDataNoticeVisibility
        {
            get { return _noReviewsDataNoticeVisibility; }
            set
            {
                _noReviewsDataNoticeVisibility = value;
                RaisePropertyChanged(() => NoReviewsDataNoticeVisibility);
            }
        }

        private bool _noRecommDataNoticeVisibility = false;

        public bool NoRecommDataNoticeVisibility
        {
            get { return _noRecommDataNoticeVisibility; }
            set
            {
                _noRecommDataNoticeVisibility = value;
                RaisePropertyChanged(() => NoRecommDataNoticeVisibility);
            }
        }

        private bool _noRelatedDataNoticeVisibility = false;

        public bool NoRelatedDataNoticeVisibility
        {
            get { return _noRelatedDataNoticeVisibility; }
            set
            {
                _noRelatedDataNoticeVisibility = value;
                RaisePropertyChanged(() => NoRelatedDataNoticeVisibility);
            }
        }

        private bool _detailsOpsVisibility = false;

        public bool DetailsOpsVisibility
        {
            get { return _detailsOpsVisibility; }
            set
            {
                _detailsOpsVisibility = value;
                RaisePropertyChanged(() => DetailsOpsVisibility);
            }
        }

        private bool _detailsEdsVisibility = false;

        public bool DetailsEdsVisibility
        {
            get { return _detailsEdsVisibility; }
            set
            {
                _detailsEdsVisibility = value;
                RaisePropertyChanged(() => DetailsEdsVisibility);
            }
        }

        private bool _myVolumesVisibility = false;

        public bool MyVolumesVisibility
        {
            get { return _myVolumesVisibility; }
            set
            {
                _myVolumesVisibility = value;
                RaisePropertyChanged(() => MyVolumesVisibility);
            }
        }

        private string _detailsSource;

        public string DetailsSource
        {
            get { return _detailsSource; }
            set
            {
                _detailsSource = value;
                RaisePropertyChanged(() => DetailsSource);
            }
        }

        private int _hiddenPivotItemIndex = -1;

        public int HiddenPivotItemIndex
        {
            get { return _hiddenPivotItemIndex; }
            set
            {
                _hiddenPivotItemIndex = value;
                RaisePropertyChanged(() => HiddenPivotItemIndex);
            }
        }

        private bool _isAddAnimeButtonEnabled = true;

        public bool IsAddAnimeButtonEnabled
        {
            get { return _isAddAnimeButtonEnabled; }
            set
            {
                _isAddAnimeButtonEnabled = value;
                RaisePropertyChanged(() => IsAddAnimeButtonEnabled);
            }
        }

        private bool _isFavouriteButtonEnabled = true;

        public bool IsFavouriteButtonEnabled
        {
            get { return _isFavouriteButtonEnabled; }
            set
            {
                _isFavouriteButtonEnabled = value;
                RaisePropertyChanged(() => IsFavouriteButtonEnabled);
            }
        }

        private bool _isFavourite;

        public bool IsFavourite
        {
            get { return _isFavourite; }
            set
            {
                _isFavourite = value;
                RaisePropertyChanged(() => IsFavourite);
            }
        }

        private bool _isRemoveAnimeButtonEnabled = true;
        private bool _areAirNotificationsEnabled;
        private bool _airingNotificationsButtonVisibility;

        public bool IsRemoveAnimeButtonEnabled
        {
            get { return _isRemoveAnimeButtonEnabled; }
            set
            {
                _isRemoveAnimeButtonEnabled = value;
                RaisePropertyChanged(() => IsRemoveAnimeButtonEnabled);
            }
        }

        public List<int> RewatchedOptions { get; } = new List<int> {0,1,2,3,4,5,6,7,8,9};

        public string RewatchingLabel => AnimeMode ? "Rewatching" : "Rereading";

        public string RewatchedLabel => AnimeMode ? "rewatched" : "reread";


        #endregion
    }
}

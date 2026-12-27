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
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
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
            => _loadCharactersCommand ?? (_loadCharactersCommand = new RelayCommand(() => { _ = LoadCharacters(); }));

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

        private string _detailBannerImage;

        /// <summary>
        ///     Wide banner used for the blurred hero backdrop. Starts as the
        ///     poster (instant first paint) and swaps to the entry's real
        ///     banner once AniList/Kitsu resolve it — the same source and
        ///     cache Today's Pick uses, so most entries resolve from disk.
        ///     Blurring a 225px poster across a desktop hero is what made
        ///     the backdrop look smeared and pixelated.
        /// </summary>
        public string DetailBannerImage
        {
            get { return _detailBannerImage; }
            set
            {
                _detailBannerImage = value;
                RaisePropertyChanged(() => DetailBannerImage);
            }
        }

        private int _bannerRequestId;
        private int _bannerResolvedForId;
        private bool _bannerResolvedForAnimeMode;

        internal void ResolveDetailBannerAsync()
        {
            var forId = Id;
            if (forId <= 0)
                return;
            var animeMode = AnimeMode;
            if (_bannerResolvedForId == forId && _bannerResolvedForAnimeMode == animeMode)
                return;
            _bannerResolvedForId = forId;
            _bannerResolvedForAnimeMode = animeMode;
            var request = ++_bannerRequestId;
            var isManga = !animeMode;
            _ = Task.Run(async () =>
            {
                try
                {
                    var banner = await AniListAiringQuery.GetBannerImageUrlAsync(forId, isManga).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(banner))
                        return;
                    // Still showing the entry this banner belongs to?
                    if (_bannerRequestId != request || Id != forId)
                        return;
                    ResourceLocator.DispatcherAdapter.Run(() =>
                    {
                        if (_bannerRequestId == request && Id == forId)
                            DetailBannerImage = banner;
                    });
                }
                catch { }
            });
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
    }
}

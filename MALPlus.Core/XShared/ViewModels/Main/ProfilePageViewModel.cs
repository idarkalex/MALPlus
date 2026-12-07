using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries.Profile;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{
public sealed partial class ProfilePageViewModel : ViewModelBase
{
    public sealed class StatBarItem
    {
        public string Label { get; set; }
        public int Value { get; set; }
        public string Percent { get; set; }
        public double Fraction { get; set; }
        public double Width { get; set; }
        public string BarColor { get; set; }
    }

    private List<int> _animeChartValues = new List<int>();

        private string _currUser;

        /// <summary>Guards against an older fetch landing after a newer navigation started.</summary>
        private int _loadGeneration;

        /// <summary>
        ///     Empties everything that belonged to the previous user before the new one loads, so
        ///     the page cannot show their header, favourites or statistics while waiting.
        /// </summary>
        private void ClearProfileForUserSwitch()
        {
            CurrentData = null;
            RaisePropertyChanged(() => CurrentData);
            RecentAnime = new List<AnimeItemViewModel>();
            RecentManga = new List<AnimeItemViewModel>();
            FavAnime = new List<AnimeItemViewModel>();
            FavManga = new List<AnimeItemViewModel>();
            FavouriteCharacters = new List<FavouriteViewModel>();
            FavouriteStaff = new List<FavouriteViewModel>();
            MyFriends = new List<MalUser>();
            MalComments = new ObservableCollection<MalComment>();
            AnimeChartValues = new List<int>();
            MangaChartValues = new List<int>();
            AnimeStatBars = new List<StatBarItem>();
            MangaStatBars = new List<StatBarItem>();
            AboutMeHtmlContent = null;
            AboutMeWebViewVisibility = false;
            LoadErrorVisibility = false;
        }

        private List<FavouriteViewModel> _favouriteCharacters;
        private List<FavouriteViewModel> _favouriteStaff;
        private List<StatBarItem> _animeStatBars = new List<StatBarItem>();
        private List<StatBarItem> _mangaStatBars = new List<StatBarItem>();
        private ObservableCollection<MalComment> _malComments = new ObservableCollection<MalComment>();
        public ProfilePageNavigationArgs PrevArgs;

        public ProfilePageViewModel()
        {
            MaxWidth = AnimeItemViewModel.MaxWidth;
        }

        /// <summary>
        ///     Which of the four profile tabs is showing: 0 General, 1 Favourites,
        ///     2 Recent updates, 3 Stats. Reset to 0 when another profile is opened, otherwise you
        ///     tap through a list on one user and land on the statistics of the next.
        /// </summary>
        private int _selectedTab;

        public int SelectedTab
        {
            get => _selectedTab;
            set
            {
                if (_selectedTab == value)
                    return;
                _selectedTab = value;
                RaisePropertyChanged(() => SelectedTab);
            }
        }

        private List<MalUser> _myFriends;
        public List<MalUser> MyFriends
        {
            get => _myFriends;
            set
            {
                _myFriends = value;
                RaisePropertyChanged(() => MyFriends);
            }
        }

        public ObservableCollection<MalComment> MalComments
        {
            get => _malComments;
            set
            {
                _malComments = value;
                RaisePropertyChanged(() => MalComments);
            }
        }

        public List<FavouriteViewModel> FavouriteCharacters
        {
            get => _favouriteCharacters;
            set
            {
                _favouriteCharacters = value;
                RaisePropertyChanged(() => FavouriteCharacters);
            }
        }

        public List<FavouriteViewModel> FavouriteStaff
        {
            get => _favouriteStaff;
            set
            {
                _favouriteStaff = value;
                RaisePropertyChanged(() => FavouriteStaff);
            }
        }

        public bool HasNoFavourites =>
            (FavAnime == null || FavAnime.Count == 0) &&
            (FavManga == null || FavManga.Count == 0) &&
            (FavouriteCharacters == null || FavouriteCharacters.Count == 0) &&
            (FavouriteStaff == null || FavouriteStaff.Count == 0);

        public bool HasNoRecentUpdates =>
            (RecentAnime == null || RecentAnime.Count == 0) &&
            (RecentManga == null || RecentManga.Count == 0) &&
            (MyFriends == null || MyFriends.Count == 0) &&
            (MalComments == null || MalComments.Count == 0);

        public bool HasNoHistory =>
            (RecentAnime == null || RecentAnime.Count == 0) &&
            (RecentManga == null || RecentManga.Count == 0);

        public event EmptyEventHander OnInitialized;



        #region Props

        private bool _emptyFavAnimeNoticeVisibility;

        private bool _emptyFavCharactersNoticeVisibility;

        private bool _emptyFavMangaNoticeVisibility;

        private bool _emptyFavPeopleNoticeVisibility;

        private bool _emptyRecentAnimeNoticeVisibility;

        private bool _emptyRecentMangaNoticeVisibility;
        private List<AnimeItemViewModel> _favAnime;
        private List<AnimeItemViewModel> _favManga;


        private bool _loadingVisibility;

        private List<int> _mangaChartValues = new List<int>();

        private ICommand _navigateDetailsCommand;

        private ICommand _navAnimeListCommand;

        private ICommand _navMangaListCommand;

        private ICommand _navigateHistoryCommand;

        public ICommand NavigateHistoryCommand
            =>
                _navigateHistoryCommand ??
                (_navigateHistoryCommand =
                    new RelayCommand(
                        () =>
                        {
                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageHistory,
                                new HistoryNavigationArgs {Source = CurrentData.User.Name});
                            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                                new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                        }));

        private ICommand _sendCommentCommand;

        public ICommand SendCommentCommand => _sendCommentCommand ?? (_sendCommentCommand = new RelayCommand(async () =>
        {
            if (string.IsNullOrEmpty(CommentText))
                return;
            IsSendCommentButtonEnabled = false;
            if (await
                ProfileCommentQueries.SendComment(CurrentData.User?.Name ?? Credentials.UserName,
                    CurrentData.ProfileMemId,
                    CommentText))
            {
                CommentText = "";
                await CurrentData.UpdateComments();
                MalComments = new ObservableCollection<MalComment>(CurrentData.Comments);
            }
            IsSendCommentButtonEnabled = true;
        }));

        private ICommand _deleteCommentCommand;

        public ICommand DeleteCommentCommand
            => _deleteCommentCommand ?? (_deleteCommentCommand = new RelayCommand<MalComment>(async comment =>
            {
                if (await ProfileCommentQueries.DeleteComment(comment.Id))
                {
                    MalComments.Remove(comment);
                    var data = CurrentData;
                    data.Comments = MalComments.ToList();
                    DataCache.SaveProfileData(_currUser, data);
                }
            }));

        private ICommand _naviagateComparisonCommand;

        public ICommand NavigateComparisonCommand
            => _naviagateComparisonCommand ?? (_naviagateComparisonCommand = new RelayCommand(() =>
            {
                ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                    new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                ViewModelLocator.GeneralMain.Navigate(PageIndex.PageListComparison,
                    new ListComparisonPageNavigationArgs {CompareWith = CurrentData.User});
            }));

        private ICommand _navigateConversationCommand;

        public ICommand NavigateConversationCommand
            => _navigateConversationCommand ?? (_navigateConversationCommand = new RelayCommand<MalComment>(comment =>
            {
                ViewModelLocator.GeneralMain.Navigate(PageIndex.PageMessageDetails,
                    new MalMessageDetailsNavArgs {WorkMode = MessageDetailsWorkMode.ProfileComments, Arg = comment});
            }));

        private bool _refreshingComments;
        private ICommand _refreshCommentsCommand;

        public ICommand RefreshCommentsCommand
            => _refreshCommentsCommand ?? (_refreshCommentsCommand = new RelayCommand(async () =>
            {
                try
                {
                    if (_refreshingComments)
                        return;
                    LoadingCommentsVisiblity = true;
                    _refreshingComments = true;
                    await CurrentData.UpdateComments();
                    MalComments = new ObservableCollection<MalComment>(CurrentData.Comments);
                }
                catch (Exception)
                {
                    ResourceLocator.SnackbarProvider.ShowText("Failed to load comments.");
                }
                finally
                {
                    // Both stayed latched on failure, so the spinner never went away
                    // and no further comment refresh could ever run.
                    _refreshingComments = false;
                    LoadingCommentsVisiblity = false;
                }

            }));

        private List<AnimeItemViewModel> _recentAnime;
        private List<AnimeItemViewModel> _recentManga;

        public ProfileData CurrentData { get; set; } = new ProfileData();

        public List<AnimeItemViewModel> RecentAnime
        {
            get => _recentAnime;
            private set
            {
                _recentAnime = value;
                RaisePropertyChanged(() => RecentAnime);
            }
        }

        public List<AnimeItemViewModel> RecentManga
        {
            get => _recentManga;
            private set
            {
                _recentManga = value;
                RaisePropertyChanged(() => RecentManga);
            }
        }

        public List<AnimeItemViewModel> FavAnime
        {
            get => _favAnime;
            private set
            {
                _favAnime = value;
                RaisePropertyChanged(() => FavAnime);
            }
        }

        public List<AnimeItemViewModel> FavManga
        {
            get => _favManga;
            private set
            {
                _favManga = value;
                RaisePropertyChanged(() => FavManga);
            }
        }

        public AnimeItemViewModel TemporarilySelectedAnimeItem
        {
            get => null;
            set
            {
                var args = PrevArgs;
                args.DesiredPivotIndex = CurrentPivotIndex;
                value?.NavigateDetails(PageIndex.PageProfile, args);
            }
        }

        public bool LoadingVisibility
        {
            get => _loadingVisibility;
            set
            {
                _loadingVisibility = value;
                RaisePropertyChanged(() => LoadingVisibility);
            }
        }

        private bool _loadErrorVisibility;

        public bool LoadErrorVisibility
        {
            get => _loadErrorVisibility;
            set
            {
                _loadErrorVisibility = value;
                RaisePropertyChanged(() => LoadErrorVisibility);
            }
        }

        private bool _commentInputBoxVisibility;

        public bool CommentInputBoxVisibility
        {
            get => _commentInputBoxVisibility;
            set
            {
                _commentInputBoxVisibility = value;
                RaisePropertyChanged(() => CommentInputBoxVisibility);
            }
        }

        public List<int> AnimeChartValues
        {
            get => _animeChartValues;
            set
            {
                _animeChartValues = value;
                RaisePropertyChanged(() => AnimeChartValues);
            }
        }

        public List<int> MangaChartValues
        {
            get => _mangaChartValues;
            set
            {
                _mangaChartValues = value;
                RaisePropertyChanged(() => MangaChartValues);
            }
        }

        public List<StatBarItem> AnimeStatBars
        {
            get => _animeStatBars;
            set
            {
                _animeStatBars = value;
                RaisePropertyChanged(() => AnimeStatBars);
            }
        }

        public List<StatBarItem> MangaStatBars
        {
            get => _mangaStatBars;
            set
            {
                _mangaStatBars = value;
                RaisePropertyChanged(() => MangaStatBars);
            }
        }

        public bool IsPinned
        {
            get
            {
                return ResourceLocator.HandyDataStorage.PinnedUsers.StoredItems.Any(
                    user => user.Name.Equals(CurrentData.User.Name, StringComparison.CurrentCultureIgnoreCase));
            }
            set
            {
                if (value)
                    ResourceLocator.HandyDataStorage.PinnedUsers.StoredItems.Add(CurrentData.User);
                else
                    ResourceLocator.HandyDataStorage.PinnedUsers.StoredItems.Remove(
                        ResourceLocator.HandyDataStorage.PinnedUsers.StoredItems.First(
                            user => user.Name.Equals(CurrentData.User.Name,
                                StringComparison.CurrentCultureIgnoreCase)));
                ViewModelLocator.GeneralHamburger.UpdatePinnedProfiles();
                RaisePropertyChanged(() => IsPinned);
            }
        }

        public static double MaxWidth { get; set; }

        public ICommand NavigateDetailsCommand
            => _navigateDetailsCommand ?? (_navigateDetailsCommand = new RelayCommand<AnimeCharacter>(NavigateDetails));

        public ICommand NavigateAnimeListCommand
            =>
                _navAnimeListCommand ??
                (_navAnimeListCommand = new RelayCommand(() =>
                {
                    ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                        new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeList,
                        new AnimeListPageNavigationArgs(0, AnimeListWorkModes.Anime)
                        {
                            ListSource = _currUser,
                            ResetBackNav = false
                        });
                }));

        public ICommand NavigateMangaListCommand
            =>
                _navMangaListCommand ??
                (_navMangaListCommand =
                    new RelayCommand(
                        () =>
                        {
                            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                                new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeList,
                                new AnimeListPageNavigationArgs(0, AnimeListWorkModes.Manga)
                                {
                                    ListSource = _currUser,
                                    ResetBackNav = false
                                });
                        }));

        public ICommand SendFriendRequestCommand =>
            _sendFriendRequestCommand ?? (_sendFriendRequestCommand = new RelayCommand<string>(
                async message =>
                {
                    if(CurrentData.ProfileMemId == null)
                        return;
                    if (await MalFriendsQueries.SendFriendRequest(CurrentData.ProfileMemId, message))
                    {
                        CurrentData.CanAddFriend = false;
                        ResourceLocator.SnackbarProvider.ShowText("Request sent");
                    }
                }));

        public ICommand RemoveFriendCommand =>
            _removeFriendCommand ?? (_removeFriendCommand = new RelayCommand(
                () =>
                {
                    if (CurrentData.ProfileMemId == null)
                        return;

                    ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput(
                        "Are you sure about removing this user from your friend list?", "You sure?", "Yup", "Nah",
                        async () =>
                        {
                            if (await MalFriendsQueries.RemoveFriend(
                                CurrentData.ProfileMemId))
                            {
                                ResourceLocator.SnackbarProvider.ShowText("Friend removed");
                            }
                        });


                }));



        public bool PinProfileVisibility
            =>
                CurrentData.User.Name != null &&
                !Credentials.UserName.Equals(CurrentData.User.Name, StringComparison.CurrentCultureIgnoreCase);


        public bool EmptyFavAnimeNoticeVisibility
        {
            get => _emptyFavAnimeNoticeVisibility;
            set
            {
                _emptyFavAnimeNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyFavAnimeNoticeVisibility);
            }
        }

        public bool EmptyFavCharactersNoticeVisibility
        {
            get => _emptyFavCharactersNoticeVisibility;
            set
            {
                _emptyFavCharactersNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyFavCharactersNoticeVisibility);
            }
        }

        public bool EmptyFavMangaNoticeVisibility
        {
            get => _emptyFavMangaNoticeVisibility;
            set
            {
                _emptyFavMangaNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyFavMangaNoticeVisibility);
            }
        }

        public bool EmptyCommentsNoticeVisibility
        {
            get => _emptyCommentsNoticeVisibility;
            set
            {
                _emptyCommentsNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyCommentsNoticeVisibility);
            }
        }

        public bool IsMyProfile
        {
            get => _isMyProfile;
            set
            {
                _isMyProfile = value;
                RaisePropertyChanged();
            }
        }

        public bool EmptyRecentMangaNoticeVisibility
        {
            get => _emptyRecentMangaNoticeVisibility;
            set
            {
                _emptyRecentMangaNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyRecentMangaNoticeVisibility);
            }
        }

        public bool EmptyRecentAnimeNoticeVisibility
        {
            get => _emptyRecentAnimeNoticeVisibility;
            set
            {
                _emptyRecentAnimeNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyRecentAnimeNoticeVisibility);
            }
        }

        public bool EmptyFavPeopleNoticeVisibility
        {
            get => _emptyFavPeopleNoticeVisibility;
            set
            {
                _emptyFavPeopleNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyFavPeopleNoticeVisibility);
            }
        }

        private bool _loadingOhersLibrariesProgressVisiblity;

        public bool LoadingOhersLibrariesProgressVisiblity
        {
            get => _loadingOhersLibrariesProgressVisiblity;
            set
            {
                _loadingOhersLibrariesProgressVisiblity = value;
                RaisePropertyChanged(() => LoadingOhersLibrariesProgressVisiblity);
            }
        }

        private bool _loadingCommentsVisiblity;

        public bool LoadingCommentsVisiblity
        {
            get => _loadingCommentsVisiblity;
            set
            {
                _loadingCommentsVisiblity = value;
                RaisePropertyChanged(() => LoadingCommentsVisiblity);
            }
        }

        private bool _loadingAboutMeVisibility;

        public bool LoadingAboutMeVisibility
        {
            get => _loadingAboutMeVisibility;
            set
            {
                _loadingAboutMeVisibility = value;
                RaisePropertyChanged(() => LoadingAboutMeVisibility);
            }
        }

        private bool _aboutMeWebViewVisibility;

        public bool AboutMeWebViewVisibility
        {
            get => _aboutMeWebViewVisibility;
            set
            {
                _aboutMeWebViewVisibility = value;
                RaisePropertyChanged(() => AboutMeWebViewVisibility);
            }
        }

        private string _commentText;

        public string CommentText
        {
            get => _commentText;
            set
            {
                _commentText = value;
                RaisePropertyChanged(() => CommentText);
            }
        }

        private string _approxTimeSpentOnAnime;

        public string ApproxTimeSpentOnAnime
        {
            get => _approxTimeSpentOnAnime;
            set
            {
                _approxTimeSpentOnAnime = value;
                RaisePropertyChanged(() => ApproxTimeSpentOnAnime);
            }
        }

        private string _approxTimeSpentOnMovies;

        public string ApproxTimeSpentOnMovies
        {
            get => _approxTimeSpentOnMovies;
            set
            {
                _approxTimeSpentOnMovies = value;
                RaisePropertyChanged(() => ApproxTimeSpentOnMovies);
            }
        }

        private string _approxTimeSpentOnAnimeAndMovies;

        public string ApproxTimeSpentOnAnimeAndMovies
        {
            get => _approxTimeSpentOnAnimeAndMovies;
            set
            {
                _approxTimeSpentOnAnimeAndMovies = value;
                RaisePropertyChanged(() => ApproxTimeSpentOnAnimeAndMovies);
            }
        }

        private bool _isSendCommentButtonEnabled = true;

        private ICommand _navigateCharacterDetailsCommand;
        private ICommand _navigateStaffDetailsCommand;
        private bool _emptyCommentsNoticeVisibility;
        private bool _areFavsExpanded;


        public bool IsSendCommentButtonEnabled
        {
            get => _isSendCommentButtonEnabled;
            set
            {
                _isSendCommentButtonEnabled = value;
                RaisePropertyChanged(() => IsSendCommentButtonEnabled);
            }
        }

        public ICommand NavigateCharacterDetailsCommand
            =>
                _navigateCharacterDetailsCommand ??
                (_navigateCharacterDetailsCommand =
                    new RelayCommand<AnimeCharacter>(
                        entry =>
                        {
                            if (ViewModelLocator.Mobile)
                            {
                                PrevArgs.DesiredPivotIndex = CurrentPivotIndex;
                                ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile, PrevArgs);
                            }
                            else if (ViewModelLocator.GeneralMain.OffContentVisibility)
                            {
                                if (ViewModelLocator.GeneralMain.CurrentOffPage == PageIndex.PageStaffDetails)
                                    ViewModelLocator.StaffDetails.RegisterSelfBackNav(int.Parse(entry.Id));
                                else if (ViewModelLocator.GeneralMain.CurrentOffPage == PageIndex.PageCharacterDetails)
                                    ViewModelLocator.CharacterDetails.RegisterSelfBackNav(int.Parse(entry.Id));
                            }
                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageCharacterDetails,
                                new CharacterDetailsNavigationArgs {Id = int.Parse(entry.Id)});
                        }));

        public ICommand NavigateStaffDetailsCommand
            =>
                _navigateStaffDetailsCommand ??
                (_navigateStaffDetailsCommand =
                    new RelayCommand<FavouriteBase>(
                        entry =>
                        {
                            if (ViewModelLocator.Mobile)
                            {
                                PrevArgs.DesiredPivotIndex = CurrentPivotIndex;
                                ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile, PrevArgs);
                            }
                            else if (ViewModelLocator.GeneralMain.OffContentVisibility)
                            {
                                if (ViewModelLocator.GeneralMain.CurrentOffPage == PageIndex.PageStaffDetails)
                                    ViewModelLocator.StaffDetails.RegisterSelfBackNav(int.Parse(entry.Id));
                                else if (ViewModelLocator.GeneralMain.CurrentOffPage == PageIndex.PageCharacterDetails)
                                    ViewModelLocator.CharacterDetails.RegisterSelfBackNav(int.Parse(entry.Id));
                            }
                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageStaffDetails,
                                new StaffDetailsNaviagtionArgs {Id = int.Parse(entry.Id)});
                        }));

        public ICommand NavigateMessagingCommand
            => new RelayCommand(
                () =>
                {
                    if (ViewModelLocator.Mobile)
                        ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile, PrevArgs);
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageMessageDetails,
                        new MalMessageDetailsNavArgs
                        {
                            WorkMode = MessageDetailsWorkMode.Message,
                            NewMessageTarget = CurrentData.User.Name
                        });
                });

        public ICommand NavigateProfileCommand
            => _navigateProfileCommand ?? (_navigateProfileCommand = new RelayCommand<MalUser>(
                   user =>
                   {
                       ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                       ViewModelLocator.GeneralMain.Navigate(PageIndex.PageProfile,
                           new ProfilePageNavigationArgs {TargetUser = user.Name});
                   }));

        public ICommand NavigateFriendsCommand
            => _navigateFriendsCommand ?? (_navigateFriendsCommand = new RelayCommand(
                   () =>
                   {
                       ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                       ViewModelLocator.GeneralMain.Navigate(PageIndex.PageFriends,
                           new FriendsPageNavArgs {TargetUser = CurrentData.User});
                   }));

        public ICommand OpenMalProfileCommand => new RelayCommand(() =>
        {
            if (CurrentData?.User?.Name == null)
                return;
            ResourceLocator.SystemControlsLauncherService.LaunchUri(
                new Uri($"https://myanimelist.net/profile/{Uri.EscapeDataString(CurrentData.User.Name)}"));
        });


        private string _aboutMeHtmlContent;

        public string AboutMeHtmlContent
        {
            get => _aboutMeHtmlContent;
            set
            {
                _aboutMeHtmlContent = value;
                RaisePropertyChanged(() => AboutMeHtmlContent);
            }
        }

        private double _computedHtmlHeight = -1;
        private ICommand _navigateProfileCommand;
        private ICommand _navigateFriendsCommand;
        private bool _isMyProfile;
        private ICommand _sendFriendRequestCommand;
        private ICommand _removeFriendCommand;


        public double ComputedHtmlHeight
        {
            get => _computedHtmlHeight == -1 ? double.NaN : _computedHtmlHeight;
            set
            {
                _computedHtmlHeight = value;
                RaisePropertyChanged(() => ComputedHtmlHeight);
            }
        }

        public bool AreFavsExpanded
        {
            get => _areFavsExpanded;
            set
            {
                _areFavsExpanded = value;
                RaisePropertyChanged(() => AreFavsExpanded);
            }
        }

        /// <summary>
        ///     Used to restore pivot after navigation
        /// </summary>
        public int CurrentPivotIndex { get; set; }

        #endregion
    }
}

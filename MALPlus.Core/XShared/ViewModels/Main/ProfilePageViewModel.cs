using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using GalaSoft.MvvmLight;
using GalaSoft.MvvmLight.Command;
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
public sealed class ProfilePageViewModel : ViewModelBase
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


        public async Task LoadProfileData(ProfilePageNavigationArgs args, bool force = false)
        {
            try
            {
                if (args == null)
                    args = PrevArgs;
                else
                    PrevArgs = args;

                if (args == null)
                    return;

                AboutMeHtmlContent = null;
                AboutMeWebViewVisibility = false;
                CurrentPivotIndex = args.DesiredPivotIndex;
                RaisePropertyChanged(() => CurrentPivotIndex);

                // The VM is a singleton shared by every profile page, so the target is resolved
                // and claimed BEFORE the await. Claiming it afterwards let a second navigation
                // see a half-updated state, skip its fetch and leave the previous user's data
                // on screen until a manual refresh happened to win the race.
                var targetUser = string.IsNullOrWhiteSpace(args.TargetUser)
                    ? Credentials.UserName
                    : args.TargetUser;
                var switchingUser = !string.Equals(_currUser, targetUser, StringComparison.OrdinalIgnoreCase);
                var generation = ++_loadGeneration;

                if (switchingUser || force)
                {
                    _currUser = targetUser;
                    ClearProfileForUserSwitch();
                    LoadingVisibility = true;
                    // A different profile starts on the first tab. Without this the tab you happened to leave
                    // on carries over, so browsing to another user lands on their statistics instead of
                    // their about section.
                    SelectedTab = 0;

                    ProfileData loaded = null;
                    await Task.Run(async () => loaded = await new ProfileQuery(targetUser).GetProfileData(force));

                    // A newer navigation owns the VM now; do not paint its data with this answer.
                    if (generation != _loadGeneration)
                        return;
                    CurrentData = loaded;
                }

                if (generation != _loadGeneration)
                    return;

                if (CurrentData == null)
                {
                    ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                        "Failed to load profile, user might not exist or his profile is private.",
                        "Error loading profile.");
                    LoadErrorVisibility = true;
                    return;
                }
                LoadErrorVisibility = false;

                // The old check here was "Details is empty", which is true for plenty
                // of real accounts, so it raised a bogus error dialog over profiles
                // that loaded fine. An empty profile is not an error, and the page
                // already has per-section empty notices.

                FavAnime = new List<AnimeItemViewModel>();
                FavManga = new List<AnimeItemViewModel>();
                RecentManga = new List<AnimeItemViewModel>();
                RecentAnime = new List<AnimeItemViewModel>();
                ViewModelLocator.GeneralMain.CurrentStatus = $"{_currUser} - Profile";
                var authenticatedUser = string.Equals(targetUser, Credentials.UserName,
                    StringComparison.CurrentCultureIgnoreCase);
                IsMyProfile = authenticatedUser;
                RaisePropertyChanged(() => CurrentData);
                LoadingVisibility = false;
                RaisePropertyChanged(() => PinProfileVisibility);
                RaisePropertyChanged(() => IsPinned);
                MalComments = new ObservableCollection<MalComment>(CurrentData.Comments);
                FavouriteCharacters =
                    new List<FavouriteViewModel>(
                        CurrentData.FavouriteCharacters.Select(character => new FavouriteViewModel(character)));
                FavouriteStaff =
                    new List<FavouriteViewModel>(
                        CurrentData.FavouritePeople.Select(staff => new FavouriteViewModel(staff)));

                CommentInputBoxVisibility = !string.IsNullOrEmpty(CurrentData.ProfileMemId); //posting restricted
                LoadingAboutMeVisibility = AboutMeWebViewVisibility = false;
                if (authenticatedUser)
                {
                    var list = new List<AnimeItemViewModel>();
                    foreach (var id in CurrentData.FavouriteAnime)
                    {
                        var data = await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(id);

                        if (data != null)
                            list.Add((data as AnimeItemViewModel).ParentAbstraction.ViewModel);
                    }
                    FavAnime = list;
                    list = new List<AnimeItemViewModel>();
                    foreach (var id in CurrentData.FavouriteManga)
                    {
                        var data = await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(id, false);
                        if (data != null)
                            list.Add((data as AnimeItemViewModel).ParentAbstraction.ViewModel);
                    }
                    FavManga = list;
                    list = new List<AnimeItemViewModel>();
                    foreach (var id in CurrentData.RecentAnime)
                    {
                        var data = await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(id);
                        if (data != null)
                            list.Add((data as AnimeItemViewModel).ParentAbstraction.ViewModel);
                    }
                    RecentAnime = list;
                    list = new List<AnimeItemViewModel>();
                    foreach (var id in CurrentData.RecentManga)
                    {
                        var data = await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(id, false);
                        if (data != null)
                            list.Add((data as AnimeItemViewModel).ParentAbstraction.ViewModel);
                    }
                    RecentManga = list;
                    if (CurrentData.Friends == null || CurrentData.Friends.Count == 0)
                    {
                        try
                        {
                            var friendsList = await new FriendsQuery(args.TargetUser ?? Credentials.UserName).GetFriends();
                            if (friendsList != null && friendsList.Count > 0)
                                CurrentData.Friends = friendsList.Select(f => f.User).ToList();
                        }
                        catch (Exception)
                        {
                        }
                    }
                    MyFriends = CurrentData.Friends ?? new List<MalUser>();

                    CountTime(ResourceLocator.AnimeLibraryDataStorage.AllLoadedAuthAnimeItems);
                }
                else
                {
                    LoadingOhersLibrariesProgressVisiblity = true;
                    FavAnime = await ResolveOtherUserItems(CurrentData.FavouriteAnime, true);
                    FavManga = await ResolveOtherUserItems(CurrentData.FavouriteManga, false);
                    RecentAnime = await ResolveOtherUserItems(CurrentData.RecentAnime, true);
                    RecentManga = await ResolveOtherUserItems(CurrentData.RecentManga, false);
                    LoadingOhersLibrariesProgressVisiblity = false;
                    if (CurrentData.Friends == null || CurrentData.Friends.Count == 0)
                    {
                        try
                        {
                            var friendsList = await new FriendsQuery(args.TargetUser ?? Credentials.UserName).GetFriends();
                            if (friendsList != null && friendsList.Count > 0)
                                CurrentData.Friends = friendsList.Select(f => f.User).ToList();
                        }
                        catch (Exception)
                        {
                        }
                    }
                    MyFriends = CurrentData.Friends ?? new List<MalUser>();

                    var animeTime = TimeSpan.FromDays(CurrentData.AnimeDays);
                    ApproxTimeSpentOnAnime = FormatTime(animeTime);
                    ApproxTimeSpentOnAnimeAndMovies = FormatTime(animeTime);
                    ApproxTimeSpentOnMovies = "";
                }
                AnimeChartValues = new List<int>
                {
                    CurrentData.AnimeWatching,
                    CurrentData.AnimeCompleted,
                    CurrentData.AnimeOnHold,
                    CurrentData.AnimeDropped,
                    CurrentData.AnimePlanned
                };
        MangaChartValues = new List<int>
        {
            CurrentData.MangaReading,
            CurrentData.MangaCompleted,
            CurrentData.MangaOnHold,
            CurrentData.MangaDropped,
            CurrentData.MangaPlanned
        };

        // Drutol drew each status as a proportional bar. The VM already has the raw counts, so this
        // just converts them into display bars without duplicating the parsing logic.
        AnimeStatBars = BuildStatBars(new[]
        {
            ("Watching", CurrentData.AnimeWatching, "#3B82F6"),
            ("Completed", CurrentData.AnimeCompleted, "#22C55E"),
            ("On Hold", CurrentData.AnimeOnHold, "#EAB308"),
            ("Dropped", CurrentData.AnimeDropped, "#EF4444"),
            ("Planned", CurrentData.AnimePlanned, "#94A3B8")
        });
        MangaStatBars = BuildStatBars(new[]
        {
            ("Reading", CurrentData.MangaReading, "#3B82F6"),
            ("Completed", CurrentData.MangaCompleted, "#22C55E"),
            ("On Hold", CurrentData.MangaOnHold, "#EAB308"),
            ("Dropped", CurrentData.MangaDropped, "#EF4444"),
            ("Planned", CurrentData.MangaPlanned, "#94A3B8")
        });

                EmptyRecentAnimeNoticeVisibility = RecentAnime.Count == 0;
                EmptyRecentMangaNoticeVisibility = RecentManga.Count == 0;
                EmptyFavCharactersNoticeVisibility = CurrentData.FavouriteCharacters.Count == 0;
                EmptyFavAnimeNoticeVisibility = FavAnime.Count == 0;
                EmptyFavMangaNoticeVisibility = FavManga.Count == 0;
                EmptyFavPeopleNoticeVisibility = CurrentData.FavouritePeople.Count == 0;
                EmptyCommentsNoticeVisibility = CurrentData.Comments.Count == 0;
                RaisePropertyChanged(() => HasNoFavourites);
                RaisePropertyChanged(() => HasNoRecentUpdates);
                RaisePropertyChanged(() => HasNoHistory);
                OnInitialized?.Invoke();

                if(CurrentData.Cached)
                    RefreshCommentsCommand.Execute(null);
            }
            catch (Exception e)
            {
                //ResourceLocator.LocalDiagnostics.LogEvent($"Profile Crash: {args.TargetUser}, {e} , {e.StackTrace}");
                //ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                //    "Hmm, you have encountered bug that'm hunting. I've just sent report to myself. If everything goes well it should be gone in next release :). Sorry for inconvenience!",
                //    "Ooopsies!");
            }
            finally
            {
                // The catch above is silent, so without this the scrim stayed up and
                // hid the whole page after any failure.
                LoadingVisibility = false;
                LoadingOhersLibrariesProgressVisiblity = false;
                LoadingAboutMeVisibility = false;
                AboutMeWebViewVisibility = false;
            }

            void CountTime(List<AnimeItemAbstraction> source)
            {
                double tvs = 0;
                double movies = 0;
                foreach (var animeItemAbstraction in source)
                {
                    if (animeItemAbstraction.MyEpisodes <= 0)
                        continue;
                    if (animeItemAbstraction.Type == (int) AnimeType.TV ||
                        animeItemAbstraction.Type == (int) AnimeType.OVA)
                        tvs += 23.67 * animeItemAbstraction.MyEpisodes;
                    else if (animeItemAbstraction.Type == (int) AnimeType.Movie &&
                             animeItemAbstraction.MyStatus == AnimeStatus.Completed)
                        movies += 95.92;
                }
                var timeAnime = TimeSpan.FromMinutes(tvs);
                var timeBoth = TimeSpan.FromMinutes(tvs + movies);
                var timeMovies = TimeSpan.FromMinutes(movies);


                ApproxTimeSpentOnAnime = FormatTime(timeAnime);
                ApproxTimeSpentOnMovies = FormatTime(timeMovies);
                ApproxTimeSpentOnAnimeAndMovies = FormatTime(timeBoth);
            }
        }

        private async Task<List<AnimeItemViewModel>> ResolveOtherUserItems(IEnumerable<int> ids, bool anime)
        {
            var list = new List<AnimeItemViewModel>();
            foreach (var id in ids)
            {
                try
                {
                    var details =
                        await new AnimeGeneralDetailsQuery().GetAnimeDetails(false, id.ToString(), "", anime);
                    if (details == null)
                        continue;
                    list.Add(anime
                        ? new AnimeItemAbstraction(false, new AnimeLibraryItemData
                        {
                            Id = details.Id,
                            MalId = details.MalId,
                            Title = details.Title,
                            ImgUrl = details.ImgUrl,
                            AllEpisodes = details.AllEpisodes,
                            Type = (int)ParseAnimeType(details.Type),
                            AlternateTitle = details.AlternateTitle
                        }).ViewModel
                        : new AnimeItemAbstraction(false, new MangaLibraryItemData
                        {
                            Id = details.Id,
                            MalId = details.MalId,
                            Title = details.Title,
                            ImgUrl = details.ImgUrl,
                            AllEpisodes = details.AllEpisodes,
                            AllVolumes = details.AllVolumes,
                            Type = (int)ParseMangaType(details.Type),
                            AlternateTitle = details.AlternateTitle
                        }).ViewModel);
                }
                catch (Exception)
                {
                    // skip failed resolutions
                }
            }
            return list;
        }

        private static AnimeType ParseAnimeType(string type)
        {
            return MalTypeParser.ParseAnimeType(type);
        }

        private static MangaType ParseMangaType(string type)
        {
            return MalTypeParser.ParseMangaType(type);
        }

        private static List<StatBarItem> BuildStatBars((string Label, int Value, string ColorHex)[] items)
        {
            var total = items.Sum(item => item.Value);
            if (total < 1)
                total = 1;

            return items.Select(item =>
            {
                var percent = total == 0 ? 0 : (double)item.Value / total * 100d;
                var frac = total == 0 ? 0 : (double)item.Value / total;
                return new StatBarItem
                {
                    Label = item.Label,
                    Value = item.Value,
                    Percent = percent > 0 ? $"{percent:0}%" : "0%",
                    Fraction = frac,
                    Width = Math.Max(item.Value == 0 ? 0 : 3, 260d * item.Value / total),
                    BarColor = ColorConverter(item.ColorHex)
                };
            }).ToList();
        }

        private static string ColorConverter(string hex) => hex;

        private static string FormatTime(TimeSpan time)
        {
            var str = "";
            if (time.Days > 30)
            {
                var m = time.Days / 30;
                str = $"{m}mo ";
                time = time.Subtract(TimeSpan.FromDays(m * 30));
            }

            if (time.Days > 0)
                str += $"{time.Days}d ";
            str += $"{time.Hours}h ";
            str += $"{time.Minutes}m ";
            str += $"{time.Seconds}s ";
            return str;
        }

        private void NavigateDetails(AnimeCharacter character)
        {
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeDetails,
                new AnimeDetailsPageNavigationArgs(int.Parse(character.ShowId), character.Notes, null,
                    null)
                {
                    Source = PageIndex.PageProfile,
                    AnimeMode = character.FromAnime
                });
        }

        private async void NavigateCharacterWebPage(AnimeCharacter character)
        {
            ResourceLocator.SystemControlsLauncherService.LaunchUri(
                new Uri($"https://myanimelist.net/character/{character.Id}"));
        }

        private async void NavigatePersonWebPage(AnimeStaffPerson person)
        {
            ResourceLocator.SystemControlsLauncherService.LaunchUri(
                new Uri($"https://myanimelist.net/people/{person.Id}"));
        }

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
                catch (Exception e)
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

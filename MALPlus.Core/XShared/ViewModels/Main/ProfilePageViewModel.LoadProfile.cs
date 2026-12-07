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
    public partial class ProfilePageViewModel
    {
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
            catch (Exception)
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
    }
}

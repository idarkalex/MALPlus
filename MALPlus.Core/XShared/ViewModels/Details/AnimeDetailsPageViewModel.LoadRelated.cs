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
        public Task LoadRelatedAnime(bool force = false)
        {
            if (_loadedRelated && !force && RelatedAnime.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadRelatedAnime), async () =>
            {
                LoadingRelated = true;
                try
                {
                    RelatedAnime.Clear();
                    var related = new List<RelatedAnimeData>();
                    await Task.Run(async () => related = await new AnimeRelatedQuery(MalId, AnimeMode).GetRelatedAnime(force));
                    if (related == null)
                    {
                        NoRelatedDataNoticeVisibility = true;
                        return;
                    }

                    // A long-runner returns a huge related list and every entry is an image cell.
                    // Binding all of them the moment the tab becomes visible blocked the main
                    // thread for over five seconds and the system killed the app with an ANR
                    // ("Input dispatching timed out", 269 slow frame callbacks). The grid
                    // virtualises, but the first batch still has to be measured and decoded, so
                    // the list itself has to be bounded.
                    if (related.Count > MaxRelatedEntries)
                        related = related.Take(MaxRelatedEntries).ToList();

                    // Pre-index library items once for O(1) matching
                    var animeLib = _animeLibraryDataStorage?.AllLoadedAuthAnimeItems;
                    Dictionary<int, AnimeItemAbstraction> animeLookup = null;
                    if (animeLib != null)
                    {
                        animeLookup = new Dictionary<int, AnimeItemAbstraction>(animeLib.Count * 2);
                        foreach (var a in animeLib)
                        {
                            if (!a.RepresentsAnime) continue;
                            if (a.MalId > 0) animeLookup[a.MalId] = a;
                            if (a.Id > 0) animeLookup[a.Id] = a;
                        }
                    }
                    var mangaLib = _animeLibraryDataStorage?.AllLoadedAuthMangaItems;
                    Dictionary<int, AnimeItemAbstraction> mangaLookup = null;
                    if (mangaLib != null)
                    {
                        mangaLookup = new Dictionary<int, AnimeItemAbstraction>(mangaLib.Count * 2);
                        foreach (var m in mangaLib)
                        {
                            if (m.RepresentsAnime) continue;
                            if (m.MalId > 0) mangaLookup[m.MalId] = m;
                            if (m.Id > 0) mangaLookup[m.Id] = m;
                        }
                    }

                    _loadedRelated = true;
                    foreach (var item in related)
                    {
                        item.AirDayTillBind = ComputeAirCountdown(item.Id);
                        var isAnimeItem = item.Type == RelatedItemType.Anime || (item.Type != RelatedItemType.Manga && AnimeMode);
                        AnimeItemAbstraction libraryMatch = null;
                        if (isAnimeItem)
                            animeLookup?.TryGetValue(item.Id, out libraryMatch);
                        else
                            mangaLookup?.TryGetValue(item.Id, out libraryMatch);

                        var libraryViewModel = libraryMatch?.ViewModel;
                        item.IsOnMyList = libraryMatch != null;
                        item.MyEpisodesForBadge = libraryMatch?.MyEpisodes ?? 0;
                        item.MyStatusForBadge = item.IsOnMyList
                            ? libraryViewModel?.MyStatusBindShort
                            : string.Empty;

                        if (libraryViewModel != null)
                        {
                            if (string.IsNullOrEmpty(item.MediaType) && !string.IsNullOrEmpty(libraryViewModel.TypeTag))
                                item.MediaType = libraryViewModel.TypeTag;
                            if (string.IsNullOrEmpty(item.ScoreTag) && !string.IsNullOrEmpty(libraryViewModel.CardScore))
                                item.ScoreTag = libraryViewModel.CardScore;
                            if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(libraryViewModel.SeasonTag))
                                item.SeasonTag = libraryViewModel.SeasonTag;
                            if (!string.IsNullOrEmpty(libraryViewModel.BottomAirTag))
                                item.BottomAirTag = libraryViewModel.BottomAirTag;
                        }
                        else
                        {
                            if (DataCache.TryRetrieveDataForId(item.Id, out var vd))
                            {
                                if (string.IsNullOrEmpty(item.ScoreTag) && vd.GlobalScore > 0)
                                    item.ScoreTag = vd.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

                                if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(vd.AirStartDate))
                                {
                                    var s = Utils.Utilities.SeasonToCapitalLetterWithYear(vd.AirStartDate);
                                    if (!string.IsNullOrEmpty(s) && s != "N/A")
                                        item.SeasonTag = s;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(item.BottomAirTag))
                        {
                            var air = AnimeItemViewModel.ResolveAirCountdown(item.Id, null);
                            item.BottomAirTag = !string.IsNullOrEmpty(air) ? air : item.AirDayTillBind;
                        }
                    }

                    RelatedAnime.ReplaceRange(related);
                    NoRelatedDataNoticeVisibility = RelatedAnime.Count <= 0;
                }
                catch (Exception)
                {
                }
                finally
                {
                    LoadingRelated = false;
                }
            });
        }


        public async Task LoadMangaAuthorsAsync(bool force = false)
        {
            if (AnimeMode || (_mangaAuthorsLoaded && !force))
                return;

            var entryId = Id;
            var authors = _authorDetails.Where(a => a.Id > 0).ToList();
            if (authors.Count == 0)
            {
                try
                {
                    var fresh = await new AnimeGeneralDetailsQuery().GetAnimeDetails(true, entryId.ToString(), Title, false);
                    if (Id != entryId)
                        return;
                    if (fresh?.AuthorDetails != null && fresh.AuthorDetails.Count > 0)
                    {
                        _authorDetails = fresh.AuthorDetails;
                        RaisePropertyChanged(() => StaffTabTitle);
                        RaisePropertyChanged(() => HasMangaAuthors);
                        authors = _authorDetails.Where(a => a.Id > 0).ToList();
                    }
                }
                catch { }
            }
            if (authors.Count == 0)
            {
                _mangaAuthorsLoaded = true;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
                return;
            }

            LoadingMangaAuthors = true;
            try
            {
                var results = new List<MangaAuthorProfile>();
                foreach (var author in authors)
                {
                    MALPlus.Models.Models.ScrappedDetails.StaffDetailsData staffData = null;
                    try
                    {
                        staffData = await new MALPlus.XShared.Comm.Details.StaffDetailsQuery(author.Id)
                            .GetStaffDetails(force);
                    }
                    catch { }

                    if (Id != entryId)
                        return;

                    var bio = staffData?.Details != null && staffData.Details.Count > 0
                        ? string.Join("\n\n", staffData.Details.Where(d => !string.IsNullOrWhiteSpace(d)))
                        : "";
                    if (!string.IsNullOrWhiteSpace(bio))
                        bio = Regex.Replace(bio, @"\s+\n", "\n").Trim();

                    var works = (staffData?.StaffPositions ?? new List<AnimeLightEntry>())
                        .Where(w => w != null && w.Id > 0)
                        .GroupBy(w => (w.Id, w.IsAnime))
                        .Select(g => g.First())
                        .Take(12)
                        .ToList();

                    results.Add(new MangaAuthorProfile
                    {
                        Id = author.Id,
                        Name = !string.IsNullOrWhiteSpace(staffData?.Name) ? staffData.Name : author.Name,
                        Role = author.Role,
                        ImgUrl = staffData?.ImgUrl ?? "",
                        Bio = bio,
                        Works = works
                    });
                }

                if (Id != entryId)
                    return;

                MangaAuthors.Clear();
                foreach (var item in results)
                    MangaAuthors.Add(item);
                _mangaAuthorsLoaded = true;
            }
            finally
            {
                LoadingMangaAuthors = false;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
            }
        }

        private bool _loadedFullCharacters;
        private bool _loadedFullStaff;

        public bool ShowAllCharactersButtonVisible => _loadedCharacters && !_loadedFullCharacters && !LoadingCharactersVisibility;
        public bool ShowAllStaffButtonVisible => AnimeMode && _loadedCharacters && !_loadedFullStaff && !LoadingCharactersVisibility;

        public async Task LoadFullCharactersAsync()
        {
            if (_loadedFullCharacters || MalId <= 0)
                return;

            try
            {
                if (AnimeMode)
                {
                    var full = await new AnimeCharactersStaffQuery(MalId, true).GetCharStaffData(force: false, minFavorites: null, relevantOnly: false);
                    if (full?.AnimeCharacterPairs == null || full.AnimeCharacterPairs.Count == 0)
                        return;

                    var currentStaff = AnimeStaffData?.AnimeStaff;
                    var mapped = await Task.Run(() => new AnimeStaffDataViewModels(full));
                    if (currentStaff != null)
                        mapped.AnimeStaff = currentStaff;
                    AnimeStaffData = mapped;
                }
                else
                {
                    var full = await new AnimeCharactersStaffQuery(MalId, false).GetMangaCharStaffData(force: false, minFavorites: null, relevantOnly: false);
                    if (full?.AnimeCharacterPairs == null || full.AnimeCharacterPairs.Count == 0)
                        return;

                    MangaCharacterData = await Task.Run(() =>
                        full.AnimeCharacterPairs.Select(p => new FavouriteViewModel(p.AnimeCharacter)).ToList());
                }

                _loadedFullCharacters = true;
                RefreshShowAllButtons();
            }
            catch (Exception)
            {
            }
        }

        public void RefreshShowAllButtons()
        {
            RaisePropertyChanged(() => ShowAllCharactersButtonVisible);
            RaisePropertyChanged(() => ShowAllStaffButtonVisible);
        }

        public async Task LoadFullStaffAsync()
        {
            if (_loadedFullStaff || !AnimeMode || MalId <= 0)
                return;

            try
            {
                var full = await new AnimeCharactersStaffQuery(MalId, true).GetCharStaffData(force: false, minFavorites: null, relevantOnly: false);
                if (full?.AnimeStaff == null || full.AnimeStaff.Count == 0)
                    return;

                var currentPairs = AnimeStaffData?.AnimeCharacterPairs;
                var mapped = await Task.Run(() => new AnimeStaffDataViewModels(full));
                if (currentPairs != null)
                    mapped.AnimeCharacterPairs = currentPairs;
                AnimeStaffData = mapped;
                _loadedFullStaff = true;
                RefreshShowAllButtons();
            }
            catch (Exception)
            {
            }
        }

        public async Task LoadCharacters(bool force = false, bool relevantOnly = true)
        {
            bool alreadyLoaded = AnimeMode
                ? (_loadedCharacters && !force && MalId > 0 && AnimeStaffData != null && (relevantOnly || _loadedFullCharacters))
                : (_loadedCharacters && !force && MalId > 0 && MangaCharacterData != null && (relevantOnly || _loadedFullCharacters));
            if (alreadyLoaded)
                return;

            var isExpanding = _loadedCharacters && !relevantOnly && !force;
            try
            {
                if (!isExpanding)
                {
                    LoadingCharactersVisibility = true;
                    LoadCharactersButtonVisibility = false;
                }
                RaisePropertyChanged(() => ShowAllCharactersButtonVisible);
                int? minFavorites = relevantOnly ? 1 : null;

                if (AnimeMode)
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetCharStaffData(force, minFavorites, relevantOnly);
                    if (data == null)
                    {
                        return;
                    }
                    // Map off the UI thread: building hundreds of pair view models
                    // in the continuation after the fetch blocked the first frame
                    // of the Characters/Staff tabs.
                    AnimeStaffData = await Task.Run(() => new AnimeStaffDataViewModels(data));
                    MangaCharacterData = null;
                    _loadedCharacters = true;
                    _loadedFullCharacters = !relevantOnly;
                    _loadedFullStaff = !relevantOnly;
                    RaisePropertyChanged(() => ShowAllCharactersButtonVisible);
                    RaisePropertyChanged(() => ShowAllStaffButtonVisible);
                    var pairCount = AnimeStaffData?.AnimeCharacterPairs?.Count ?? 0;
                    var staffCount = AnimeStaffData?.AnimeStaff?.Count ?? 0;
                    CharactersGridVisibility = true;
                }
                else
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetMangaCharStaffData(force, minFavorites, relevantOnly);
                    if (data == null)
                    {
                        return;
                    }
                    var mangaPairs = data.AnimeCharacterPairs;
                    MangaCharacterData = await Task.Run(() =>
                        mangaPairs.Select(p => new FavouriteViewModel(p.AnimeCharacter)).ToList());
                    AnimeStaffData = null;
                    _loadedCharacters = true;
                    _loadedFullCharacters = !relevantOnly;
                    _loadedFullStaff = !relevantOnly;
                    RaisePropertyChanged(() => ShowAllCharactersButtonVisible);
                    RaisePropertyChanged(() => ShowAllStaffButtonVisible);
                    MangaCharacterGridVisibility = true;
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                LoadingCharactersVisibility = false;
                LoadCharactersButtonVisibility = false;
                RefreshShowAllButtons();
            }
        }


        public async Task<List<AnimeVideoData>> GetPromotionalVideosAsync(bool force = false)
        {
            if (AvailableVideos.Count > 0 && !force)
                return AvailableVideos.ToList();

            LoadingVideosVisibility = true;
            try
            {
                var videos = await new AnimeVideosQuery(Id).GetVideos(force);
                AvailableVideos.Clear();
                if (videos != null && videos.Count > 0)
                {
                    foreach (var animeVideoData in videos)
                    {
                        AvailableVideos.Add(animeVideoData);
                    }

                    _loadedVideos = true;
                    NoVideosNoticeVisibility = false;
                    return videos;
                }

                _loadedVideos = true;
                NoVideosNoticeVisibility = true;
                return new List<AnimeVideoData>();
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeDetails", $"Failed to load promotional videos: {ex.Message}");
                return new List<AnimeVideoData>();
            }
            finally
            {
                LoadingVideosVisibility = false;
            }
        }

        private async void LoadVideos(bool force = false)
        {
            if (LoadingVideosVisibility || (_loadedVideos && !force))
                return;
            await GetPromotionalVideosAsync(force);
        }

        public async Task OpenVideo(AnimeVideoData data)
        {
            try
            {
                var handler = RequestVideoPlayback;
                if (handler != null)
                    handler(data.YtLink);
                else
                    ResourceLocator.SystemControlsLauncherService.LaunchUri(new Uri(data.YtLink));
            }
            catch (Exception)
            {
                ResourceLocator.MessageDialogProvider.ShowMessageDialog("Something went wrong with loading this video, probably google has messed again with their api again... yay!","Unable to load youtube video!");
            }
        }
    }
}

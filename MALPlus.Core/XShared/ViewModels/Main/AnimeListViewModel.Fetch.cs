using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels.Interfaces;
using AnimeType = MALPlus.Models.Enums.AnimeType;
using MangaType = MALPlus.Models.Enums.MangaType;

namespace MALPlus.XShared.ViewModels.Main
{
    public partial class AnimeListViewModel
    {
        private bool _attemptedMangaFetch;
        private bool _attemptedAnimeFetch;
        private readonly Dictionary<string, DateTime> _lastBgSyncUtc = new();
        private readonly HashSet<string> _bgSyncInFlight = new();
        private static readonly TimeSpan BackgroundRevalidateInterval = TimeSpan.FromMinutes(3);

        /// <summary>
        ///     Feteches manga and anime data for currstnt ListSource.
        /// </summary>
        /// <param name="force">Forces downloading new data from MAL.</param>
        /// <param name="modeOverride">
        ///     When we are accessing deatils or top anime/manga without having it pulled we can use this
        ///     override to fetch this data and do nothing else with it.That way we will avoid situation where item is on user's
        ///     list
        ///     but it wasn't downloaded by the application.
        /// </param>
        /// <returns></returns>
        private bool _fetching;

        public async Task FetchData(bool force = false, AnimeListWorkModes? modeOverride = null)
        {
            if (_fetching)
            {
                if (!force)
                {
                    if (modeOverride == null)
                        Loading = false;
                    return;
                }
                var timeout = 0;
                while (_fetching && timeout < 20)
                {
                    await Task.Delay(100);
                    timeout++;
                }
                if (_fetching)
                    _fetching = false;
            }
            _fetching = true;
            try
            {
                await FetchDataCore(force, modeOverride);
            }
            catch (Exception)
            {
                LoadError = "Could not load your list. Pull down to try again.";
                LoadErrorVisibility = true;
            }
            finally
            {
                _fetching = false;
                // Without this the loading indicator stays on forever after any failure.
                if (AnimeItems == null || AnimeItems.Count == 0)
                    Loading = false;
            }
        }

        private async Task FetchDataCore(bool force, AnimeListWorkModes? modeOverride)
        {
            var requestedMode = modeOverride ?? WorkMode;
            if (string.IsNullOrWhiteSpace(ListSource) && !string.IsNullOrWhiteSpace(Credentials.UserName))
            {
                ListSource = Credentials.UserName;
            }

            CoreLog.Info("AnimeList", $"fetch: source={ListSource} mode={requestedMode} force={force} auth={Credentials.Authenticated}");

            // The status filter is part of the request, not just the source: ListSource only holds
            // the user name, so without it here every status change looked like the request that
            // was already loaded and returned early with the spinner left on.
            //
            // AND what is actually drawn has to match too. The memo above records what was asked
            // for, but the panels overwrite the grid through a different path that never touches
            // it, so coming back from Seasonal or a Top list it still claimed the library was
            // loaded, took the early return and repainted nothing. The grid came up empty until
            // a manual refresh. Written as a separate condition rather than as "clear the memo
            // when entering a panel" because that would be one more list of panel modes to
            // remember when a new one is added, and this one cannot be forgotten: any reuse of
            // this page goes through RefreshList, which sets it.
            var hasItems = (AnimeItems?.Count ?? 0) > 0 || (DisplayedItems?.Count ?? 0) > 0;
            var sameRequest = !force && hasItems && _prevListSource == ListSource && _prevWorkMode == requestedMode &&
                              _prevStatus == (int)GetDesiredStatus() &&
                              _displayedMode == requestedMode &&
                              _displayedStatus == (int)GetDesiredStatus();
            if (sameRequest)
            {
                if (_prevSortOption != SortOption || _prevSortDescending != SortDescending)
                {
                    _prevSortOption = SortOption;
                    _prevSortDescending = SortDescending;
                    RefreshList();
                }
                // Nothing to fetch, so nothing will lower the spinner the caller already raised.
                Loading = false;
                TryScheduleBackgroundRevalidate(ListSource, requestedMode);
                return;
            }
            _prevSortOption = SortOption;
            _prevSortDescending = SortDescending;
            if (WorkMode == requestedMode)
                _prevWorkMode = WorkMode;
            _prevListSource = ListSource;
            _prevStatus = (int)GetDesiredStatus();

            LoadError = null;
            LoadErrorVisibility = false;
            Loading = modeOverride == null;
            BtnSetSourceVisibility = false;
            EmptyNoticeVisibility = false;

            if (string.IsNullOrWhiteSpace(ListSource) && !string.IsNullOrWhiteSpace(Credentials.UserName))
                ListSource = Credentials.UserName;

            if (string.IsNullOrWhiteSpace(ListSource))
            {
                EmptyNoticeVisibility = true;
                EmptyNoticeContent = "We have come up empty...\nList source is not set.\nLog in or set it manually.";
                BtnSetSourceVisibility = true;
            }
            else
            {
                EmptyNoticeContent = "We have come up empty...";
            }

            List<AnimeItemAbstraction> pendingAddedAuthItems = null;
            switch (requestedMode)
            {
                case AnimeListWorkModes.Anime:
                    _attemptedAnimeFetch = true;
                    _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions = new List<AnimeItemAbstraction>();
                    if (force)
                    {
                        _animeLibraryDataStorage.AllLoadedAuthAnimeItems = new List<AnimeItemAbstraction>();
                        _animeLibraryDataStorage.HasLoadedAuthAnimeLibrary = false;
                    }
                    else if (string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase) &&
                             _animeLibraryDataStorage.AllLoadedAuthAnimeItems.Count > 0)
                    {
                        if (_animeLibraryDataStorage.HasLoadedAuthAnimeLibrary)
                            _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions = _animeLibraryDataStorage.AllLoadedAuthAnimeItems;
                        else
                            pendingAddedAuthItems = _animeLibraryDataStorage.AllLoadedAuthAnimeItems.ToList();
                    }

                    if (_animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Count > 0)
                    {
                        foreach (var item in _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions)
                            item?.ViewModel?.DisableRank();
                    }
                    break;
                case AnimeListWorkModes.Manga:
                    _attemptedMangaFetch = true;
                    _animeLibraryDataStorage.AllLoadedMangaItemAbstractions = new List<AnimeItemAbstraction>();
                    if (force)
                    {
                        _animeLibraryDataStorage.AllLoadedAuthMangaItems = new List<AnimeItemAbstraction>();
                        _animeLibraryDataStorage.HasLoadedAuthMangaLibrary = false;
                    }
                    else if (string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase) &&
                             _animeLibraryDataStorage.AllLoadedAuthMangaItems.Count > 0)
                    {
                        if (_animeLibraryDataStorage.HasLoadedAuthMangaLibrary)
                            _animeLibraryDataStorage.AllLoadedMangaItemAbstractions = _animeLibraryDataStorage.AllLoadedAuthMangaItems;
                        else
                            pendingAddedAuthItems = _animeLibraryDataStorage.AllLoadedAuthMangaItems.ToList();
                    }

                    if (_animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Count > 0)
                    {
                        foreach (var item in _animeLibraryDataStorage.AllLoadedMangaItemAbstractions)
                            item?.ViewModel?.DisableRank();
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }


            if (requestedMode == AnimeListWorkModes.Anime ? _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Count == 0 : _animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Count == 0)
            {
                List<ILibraryData> data = null;
                List<ILibraryData> cachedData = null;
                List<ILibraryData> cachedDataManga = null;
                if (Settings.EnableOfflineSync &&
                    ResourceLocator.ConnectionInfoProvider.HasInternetConnection)
                {
                    if(Settings.AnimeSyncRequired)
                        cachedData = await DataCache.RetrieveDataForUser(ListSource, AnimeListWorkModes.Anime);
                    if (Settings.MangaSyncRequired)
                        cachedDataManga = await DataCache.RetrieveDataForUser(ListSource, AnimeListWorkModes.Manga);
                    force = cachedData != null || cachedDataManga != null || force;
                }
                await Task.Run(async () => data =
                    await new LibraryListQuery(ListSource, requestedMode).GetLibrary(force));
                if (!force && (data == null || data.Count == 0))
                    data = await DataCache.RetrieveDataForUser(ListSource, requestedMode, ignoreExpiration: true);
                if (data == null || data.Count == 0)
                {
                    //no data?
                    RefreshList();
                    return;
                }

                var auth = Credentials.Authenticated && string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase);
                switch (requestedMode)
                {
                    case AnimeListWorkModes.Anime:

                        bool failed = false;
                        if (cachedData != null) //we have to sync
                        {
                            AnimeUpdateQuery.SuppressOfflineSync = true;
                            foreach (var cachedEntry in cachedData)
                            {
                                var syncedItem =
                                    data.FirstOrDefault(libraryData => libraryData.Id == cachedEntry.Id);
                                if (syncedItem != null)
                                {
                                    if (cachedEntry.LastWatched > syncedItem.LastWatched)
                                    {
                                        var query = new AnimeUpdateQuery(
                                            new AnimeItemAbstraction(true, cachedEntry as AnimeLibraryItemData)
                                                .ViewModel);
                                        var result = await query.GetRequestResponse();
                                        if (result != "Updated")
                                        {
                                            failed = true;
                                            break;
                                        }
                                    }
                                }
                            }
                            AnimeUpdateQuery.SuppressOfflineSync = false;
                            if (!failed) //403 for example
                            {
                                Settings.AnimeSyncRequired = false;
                                await Task.Run(async () => data =
                                    await new LibraryListQuery(ListSource, requestedMode).GetLibrary(force));
                            }

                        }

                        if (cachedDataManga != null && !failed) //we have to sync
                        {
                            var mangaData = await Task.Run(async () =>
                                await new LibraryListQuery(ListSource, AnimeListWorkModes.Manga).GetLibrary(force));
                            MangaUpdateQuery.SuppressOfflineSync = true;
                            foreach (var cachedEntry in cachedDataManga)
                            {
                                var syncedItem =
                                    mangaData.FirstOrDefault(libraryData => libraryData.Id == cachedEntry.Id);
                                if (syncedItem != null)
                                {
                                    if (cachedEntry.LastWatched > syncedItem.LastWatched)
                                    {
                                        var query = new MangaUpdateQuery(
                                            new AnimeItemAbstraction(true, cachedEntry as MangaLibraryItemData)
                                                .ViewModel);
                                        var result = await query.GetRequestResponse();
                                        if (result != "Updated")
                                        {
                                            failed = true;
                                            break;
                                        }
                                    }
                                }
                            }
                            MangaUpdateQuery.SuppressOfflineSync = false;
                            if (!failed) //403 for example
                            {
                                Settings.MangaSyncRequired = false;
                            }
                        }



                        foreach (var item in data)
                            _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Add(new AnimeItemAbstraction(auth, item as AnimeLibraryItemData));

                        if (pendingAddedAuthItems != null && pendingAddedAuthItems.Count > 0)
                        {
                            foreach (var pending in pendingAddedAuthItems)
                            {
                                if (pending != null && !_animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Any(a => a.Id == pending.Id || (pending.MalId > 0 && a.MalId == pending.MalId)))
                                    _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Add(pending);
                            }
                        }

                        if (string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase))
                        {
                            _animeLibraryDataStorage.AllLoadedAuthAnimeItems = _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions;
                            _animeLibraryDataStorage.HasLoadedAuthAnimeLibrary = true;
                        }

                        break;
                    case AnimeListWorkModes.Manga:
                        foreach (var item in data)
                            _animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Add(new AnimeItemAbstraction(auth && Settings.SelectedApiType == ApiType.Mal, item as MangaLibraryItemData)); //read only manga for hummingbird

                        if (pendingAddedAuthItems != null && pendingAddedAuthItems.Count > 0)
                        {
                            foreach (var pending in pendingAddedAuthItems)
                            {
                                if (pending != null && !_animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Any(a => a.Id == pending.Id || (pending.MalId > 0 && a.MalId == pending.MalId)))
                                    _animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Add(pending);
                            }
                        }

                        if (string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase))
                        {
                            _animeLibraryDataStorage.AllLoadedAuthMangaItems = _animeLibraryDataStorage.AllLoadedMangaItemAbstractions;
                            _animeLibraryDataStorage.HasLoadedAuthMangaLibrary = true;
                        }
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }

                LibraryVersion++;
            }

            _fetching = false;
            if (WorkMode != requestedMode)
                return; // manga or anime is loaded top manga can proceed loading something else

            AppBtnGoBackToMyListVisibility = Credentials.Authenticated && !string.Equals(ListSource, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase) ? true : false;
            // The old "load tags" line here rebuilt a search-suggestion list from every
            // entry in the library (Tags splits Notes on every access, so a 1500-entry
            // library meant 1500 list allocations + 1500 string splits) on the main
            // thread, on every fetch. Its destination, MainViewModelBase.SearchHints,
            // is a plain property that nothing in the MAUI app binds to.
            RefreshList();
            LoadError = null;
            LoadErrorVisibility = false;

            if (force)
                _lastBgSyncUtc[$"{ListSource?.ToLowerInvariant()}|{(int)requestedMode}"] = DateTime.UtcNow;
            else if (modeOverride == null)
                TryScheduleBackgroundRevalidate(ListSource, requestedMode);
        }

        private void TryScheduleBackgroundRevalidate(string source, AnimeListWorkModes mode)
        {
            if (string.IsNullOrWhiteSpace(source))
                return;
            if (mode != AnimeListWorkModes.Anime && mode != AnimeListWorkModes.Manga)
                return;
            if (!ResourceLocator.ConnectionInfoProvider.HasInternetConnection)
                return;
            if (Settings.EnableOfflineSync && (Settings.AnimeSyncRequired || Settings.MangaSyncRequired))
                return;

            var syncKey = $"{source.ToLowerInvariant()}|{(int)mode}";
            lock (_bgSyncInFlight)
            {
                if (_bgSyncInFlight.Contains(syncKey))
                    return;
                if (_lastBgSyncUtc.TryGetValue(syncKey, out var last) &&
                    DateTime.UtcNow - last < BackgroundRevalidateInterval)
                    return;
                _bgSyncInFlight.Add(syncKey);
                _lastBgSyncUtc[syncKey] = DateTime.UtcNow;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var fresh = await new LibraryListQuery(source, mode).GetLibrary(force: true, silentOnFailure: true);
                    if (fresh == null || fresh.Count == 0)
                        return;

                    var isOwn = string.Equals(source, Credentials.UserName, StringComparison.CurrentCultureIgnoreCase);
                    List<AnimeItemAbstraction> existing;
                    if (mode == AnimeListWorkModes.Anime)
                    {
                        existing = isOwn
                            ? _animeLibraryDataStorage.AllLoadedAuthAnimeItems
                            : _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions;
                    }
                    else
                    {
                        existing = isOwn
                            ? _animeLibraryDataStorage.AllLoadedAuthMangaItems
                            : _animeLibraryDataStorage.AllLoadedMangaItemAbstractions;
                    }

                    var currentSig = ComputeLibrarySignature(existing?.Where(a => a?.EntryData != null).Select(a => a.EntryData));
                    var freshSig = ComputeLibrarySignature(fresh);
                    if (currentSig == freshSig)
                        return;

                    var auth = Credentials.Authenticated && isOwn;
                    var rebuilt = new List<AnimeItemAbstraction>(fresh.Count);
                    if (mode == AnimeListWorkModes.Anime)
                    {
                        foreach (var item in fresh)
                            rebuilt.Add(new AnimeItemAbstraction(auth, item as AnimeLibraryItemData));
                    }
                    else
                    {
                        var mangaAuth = auth && Settings.SelectedApiType == ApiType.Mal;
                        foreach (var item in fresh)
                            rebuilt.Add(new AnimeItemAbstraction(mangaAuth, item as MangaLibraryItemData));
                    }

                    ResourceLocator.DispatcherAdapter.Run(() =>
                    {
                        if (mode == AnimeListWorkModes.Anime)
                        {
                            if (isOwn)
                                _animeLibraryDataStorage.AllLoadedAuthAnimeItems = rebuilt;
                            if (WorkMode == mode && string.Equals(ListSource, source, StringComparison.OrdinalIgnoreCase))
                            {
                                _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions = rebuilt;
                                LibraryVersion++;
                                RefreshList();
                            }
                        }
                        else
                        {
                            if (isOwn)
                                _animeLibraryDataStorage.AllLoadedAuthMangaItems = rebuilt;
                            if (WorkMode == mode && string.Equals(ListSource, source, StringComparison.OrdinalIgnoreCase))
                            {
                                _animeLibraryDataStorage.AllLoadedMangaItemAbstractions = rebuilt;
                                LibraryVersion++;
                                RefreshList();
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("AnimeList", $"MALPLUS bg revalidate failed ({mode}): {ex.Message}");
                }
                finally
                {
                    lock (_bgSyncInFlight)
                    {
                        _bgSyncInFlight.Remove(syncKey);
                    }
                }
            });
        }

        private static string ComputeLibrarySignature(IEnumerable<ILibraryData> items)
        {
            if (items == null)
                return string.Empty;

            unchecked
            {
                var ordered = items.OrderBy(i => i.Id).ToList();
                long hash = 17 + ordered.Count * 397L;
                foreach (var it in ordered)
                {
                    hash = hash * 31 + it.Id;
                    hash = hash * 31 + (int)it.MyStatus;
                    hash = hash * 31 + it.MyEpisodes;
                    hash = hash * 31 + (int)Math.Round(it.MyScore * 10);
                    hash = hash * 31 + (it.IsRewatching ? 1 : 0);
                    hash = hash * 31 + (int)it.Priority;
                    if (it is MangaLibraryItemData m)
                        hash = hash * 31 + m.MyVolumes;
                    if (!string.IsNullOrEmpty(it.Notes))
                        hash = hash * 31 + StringComparer.Ordinal.GetHashCode(it.Notes);
                    if (!string.IsNullOrEmpty(it.Comment))
                        hash = hash * 31 + StringComparer.Ordinal.GetHashCode(it.Comment);
                }
                return $"{ordered.Count}:{hash}";
            }
        }
    }
}

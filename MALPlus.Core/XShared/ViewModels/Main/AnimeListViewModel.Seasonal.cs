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
        /// <summary>
        ///     Fetches seasonal data and top manga/anime.
        ///     Results are saved in appropriate containers for further operations.
        /// </summary>
        /// <param name="force"></param>
        /// <returns></returns>
        private bool _fetchingSeasonal;

        /// <summary>
        ///     Fetches the seasonal panels.
        /// </summary>
        /// <remarks>
        ///     The concurrent guard used to be an unconditional early return, which quietly threw away
        ///     the request that arrived while one was running: switching season fast enough left the
        ///     grid holding whichever fetch happened to be in progress rather than the one asked for.
        ///     A caller that can be superseded passes a token and is cancelled instead; only a caller
        ///     with no such token still defers.
        /// </remarks>
        private async Task FetchSeasonalData(bool force = false, int page = 0,
            CancellationToken cancellationToken = default)
        {
            if (_fetchingSeasonal && !cancellationToken.CanBeCanceled)
                return;
            _fetchingSeasonal = true;
            try
            {
                await FetchSeasonalDataCore(force, page, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer season. Nothing to report: the season that cancelled this one
                // is already loading, and an error here would be reported on top of it.
            }
            catch (Exception ex)
            {
                LoadError = "Could not load this list. Pull down to try again.";
                LoadErrorVisibility = true;
                CoreLog.Warn("AnimeList", "season error: " + ex);
            }
            finally
            {
                // Same as FetchData: an unhandled exception here used to leave the
                // guard latched and the spinner on forever.
                _fetchingSeasonal = false;
                if (AnimeItems == null || AnimeItems.Count == 0)
                    Loading = false;
            }
        }

        /// <summary>
        ///     Puts an exact season on the Seasonal panel and reloads it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Init cannot be used to change the season. Every mode whose args do not carry the full
        ///     navigation set goes through the branch that resets the season to null, and the fetch
        ///     that follows then falls back to whatever is airing now, so a season chosen inside the
        ///     panel was silently discarded and the grid never changed.
        ///     </para>
        ///     <para>
        ///     Setting the season before asking for the data is what makes it stick: the fetch takes
        ///     the season as it finds it, and the index load underneath is a no-op once the list is
        ///     populated, which is the case for every season change after the first open.
        ///     </para>
        /// </remarks>
        public async Task ShowSeasonAsync(AnimeSeason season)
        {
            if (season == null || WorkMode != AnimeListWorkModes.SeasonalAnime)
                return;

            CoreLog.Info("AnimeList", 
                $"season: asked for {season.Name} ({season.Season} {season.Year}) was {CurrentSeason?.Name}");

            CurrentSeason = season;
            if (SeasonSelection.Count == 0)
                await LoadSeasonSelection(false);

            // Whatever season was still loading is now the wrong answer, and its pages are sitting in
            // the client's queue ahead of the new ones. That is what piled up: a season is eight or
            // nine requests, so flipping through several leaves dozens queued and the season you end
            // on waits for all of them. Cancelling the previous one drops them immediately and lets
            // this season start now.
            _seasonRequest?.Cancel();
            _seasonRequest?.Dispose();
            _seasonRequest = new CancellationTokenSource();
            var token = _seasonRequest.Token;

            // The wipe cannot go through ResetForInit. That decides by comparing ListSource, work
            // mode and status, and none of the three change when only the season does, so it took the
            // "nothing to redo" branch and left the queue alone. Items reach the grid through
            // _animeItemsSet, which UpdatePageSetup drains, so the new season's items were appended
            // behind the previous season's and the grid never visibly changed.
            //
            // Wiped directly, and the request guard is reset with it: that guard is what made Top
            // Anime stop answering too, because the page keeps one view model and a season left
            // loaded in it counted as "already fetched this" for whatever came next.
            _pendingWipe = false;
            _animeItemsSet = new List<AnimeItemAbstraction>();
            AnimeItems = new SmartObservableCollection<AnimeItemViewModel>();
            _prevWorkMode = (AnimeListWorkModes)(-1);
            _prevListSource = null;
            _prevStatus = -1;
            // Cleared so a cancelled fetch never paints over the season that replaced it.
            _seasonFirstPageShown = false;
            _seasonGeneration++;

            await FetchSeasonalData(false, 0, token);
        }

        private CancellationTokenSource _seasonRequest;

        /// <summary>
        ///     Bumped on every season change. A fetch that was still running compares it before it
        ///     touches anything, so a slow season cannot paint over a newer one.
        /// </summary>
        private int _seasonGeneration;

        private async Task FetchSeasonalDataCore(bool force, int page, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadError = null;
            LoadErrorVisibility = false;

            Loading = true;
            EmptyNoticeVisibility = false;
            var setDefaultSeason = false;
            if (CurrentSeason == null)
            {
                CurrentSeason = new AnimeSeason {Name = "Airing" };
                setDefaultSeason = true;
            }
            await LoadSeasonSelection(setDefaultSeason);
            //get top or seasonal anime
            var data = new List<ISeasonalAnimeBaseData>();
            // Which season this fetch belongs to. Taken before anything is awaited, because the
            // point is to compare against whatever the panel is showing when the fetch comes back.
            var generation = _seasonGeneration;
            page = page == 0 ? 1 : page;
            switch (WorkMode)
            {
                case AnimeListWorkModes.SeasonalAnime:
                    List<SeasonalAnimeData> tResponse = null;
                    // Paints the first page while the rest of the season is still on its way. A season
                    // is eight or nine requests, and holding the grid until the last one landed was
                    // the entire wait: the first page already holds the entries worth showing, since
                    // the source returns them ordered. Whatever arrives late is added after, so a
                    // stalled page costs a shorter list rather than an empty screen.
                    var seasonQuery = new AnimeSeasonalQuery(CurrentSeason);
                    seasonQuery.FirstPageReady = batch =>
                        ShowFirstSeasonPageAsync(batch, generation, cancellationToken);
                    seasonQuery.RequestCancelled = () => cancellationToken.IsCancellationRequested;
                    await Task.Run(async () => tResponse = await seasonQuery.GetSeasonalAnime(force));
                    cancellationToken.ThrowIfCancellationRequested();
                    data.AddRange(tResponse ?? new List<SeasonalAnimeData>());
                    break;
                case AnimeListWorkModes.TopAnime:
                case AnimeListWorkModes.TopManga:
                    List<TopAnimeData> topResponse = null;
                    // A band is asked for on page one only and brings the whole range back. Handing it
                    // any other page number would ask for a slice of pages that the band reader ignores
                    // anyway, but passing the real page keeps the filtered tabs below it working off
                    // exactly the same call.
                    var topPage = HasBandRange ? 1 : page - 1;
                    var topRange = HasBandRange ? TopRangeIndex : -1;
                    await Task.Run(async () =>
                        topResponse = WorkMode == AnimeListWorkModes.TopAnime
                            ? await new AnimeTopQuery(TopAnimeWorkMode, topPage, topRange).GetTopAnimeData(force)
                            : await new AnimeTopQuery(MangaTopWorkMode, topPage, topRange).GetTopAnimeData(force));
                    data.AddRange(topResponse ?? new List<TopAnimeData>());
                    break;
                case AnimeListWorkModes.MangaAdapted:
                    List<TopAnimeData> adaptedResponse = null;
                    await Task.Run(async () =>
                        adaptedResponse = await new AnimeAdaptedToAnimeQuery(MangaAdaptedWorkMode).GetAdaptedToAnimeData(force));
                    data.AddRange(adaptedResponse ?? new List<TopAnimeData>());
                    break;
                case AnimeListWorkModes.AnimeByGenre:
                case AnimeListWorkModes.AnimeByStudio:
                    var query = WorkMode == AnimeListWorkModes.AnimeByStudio
                        ? new AnimeGenreStudioQuery(Studio, page)
                        : new AnimeGenreStudioQuery(Genre, page);
                    List<AnimeGeneralDetailsData> gResponse = null;
                    await Task.Run(async () => gResponse = await query.GetAnime());
                    int gIndex = (page - 1) * 25 + 1;
                    foreach (var gItem in gResponse ?? new List<AnimeGeneralDetailsData>())
                        data.Add(new SeasonalAnimeData
                        {
                            Id = gItem.MalId,
                            Title = gItem.Title,
                            ImgUrl = gItem.ImgUrl,
                            Episodes = gItem.AllEpisodes.ToString(),
                            Score = gItem.GlobalScore,
                            Genres = gItem.Genres,
                            Index = gIndex++,
                            Type = (int) MalTypeParser.ParseAnimeType(gItem.Type)
                        });
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
            CoreLog.Info("AnimeList", 
                $"panel: fetched {data.Count} rows for {PanelName()} ({WorkMode})");
                //if we don't have any we cannot do anything I guess...
                if (data.Count == 0)
                {
                    // Names the panel that actually failed. It used to say CurrentSeason?.Name, which
                    // on a Top panel is the placeholder the seasonal path leaves behind, so every Top
                    // filter reported "Could not load Airing" no matter which one was tapped.
                    bool hasItems = WorkMode == AnimeListWorkModes.TopAnime
                        ? _animeLibraryDataStorage.AllLoadedSeasonalAnimeItems.Count > 0
                        : (WorkMode == AnimeListWorkModes.TopManga || WorkMode == AnimeListWorkModes.MangaAdapted || WorkMode == AnimeListWorkModes.Manga)
                            ? _animeLibraryDataStorage.AllLoadedSeasonalMangaItems.Count > 0
                            : _animeItems.Count > 0;
                    if (hasItems && page > 1)
                    {
                        // One of the pages came back empty after we had already populated the list.
                        // Do not blank the whole panel and do not show the error overlay, and do
                        // NOT latch CanLoadMore off either: an empty page here is usually a
                        // throttled/refused request, and latching made the panel stop at
                        // twenty five forever until a manual refresh. Step the counter back
                        // so the next scroll trigger retries this same page.
                        CoreLog.Warn("AnimeList", $"could-not-extend {PanelName()} ({WorkMode}) requested page={page} current={CurrentPage} after existing={_animeItems.Count} items");
                        CurrentPage = Math.Max(1, page - 1);
                        return;
                    }
                    LoadError = $"Could not load {PanelName()}. Pull down to try again.";
                    LoadErrorVisibility = true;
                    RefreshList();
                    CoreLog.Warn("AnimeList", 
                        $"could-not-load {PanelName()} ({WorkMode}) requested page={page} (CurrentPage={CurrentPage}) after {AnimeItems.Count} items from {WorkMode} cache");
                    return;
                }
                LoadError = null;
                LoadErrorVisibility = false;
            List<AnimeItemAbstraction> source;
            List<AnimeItemAbstraction> target;
            if (WorkMode == AnimeListWorkModes.TopManga || WorkMode == AnimeListWorkModes.MangaAdapted)
            {
                //We have to load base mnga item first if not loaded before.
                if (_animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Count == 0 && !_attemptedMangaFetch)
                    await FetchData(false, AnimeListWorkModes.Manga);

                // Extending (page > 1) keeps the abstractions already built:
                // recreating them all per page forced a fresh view model for
                // every accumulated row on the UI thread (the 1.2-1.6s
                // list-scroll stalls at 100+ rows). AppendSeasonRows skips
                // ids already present, so only the new page is mounted.
                target = WorkMode == AnimeListWorkModes.TopManga && page > 1
                    ? (_animeLibraryDataStorage.AllLoadedSeasonalMangaItems ??= new List<AnimeItemAbstraction>())
                    : _animeLibraryDataStorage.AllLoadedSeasonalMangaItems = new List<AnimeItemAbstraction>();
                source = _animeLibraryDataStorage.AllLoadedAuthMangaItems.Count > 0 ? _animeLibraryDataStorage.AllLoadedAuthMangaItems : new List<AnimeItemAbstraction>();
            }
            else
            {
                if (_animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Count == 0 && !_attemptedAnimeFetch)
                    await FetchData(false, AnimeListWorkModes.Anime);
                if ((WorkMode == AnimeListWorkModes.AnimeByGenre || WorkMode == AnimeListWorkModes.AnimeByStudio ||
                     (WorkMode == AnimeListWorkModes.TopAnime && page > 1)))
                {
                    // Top extension reuses the rows already mounted; the
                    // cumulative page data is deduped by id in
                    // AppendSeasonRows, so only genuinely new rows build a
                    // view model.
                    target = _animeLibraryDataStorage.AllLoadedSeasonalAnimeItems;
                }
                else
                {
                    target = _animeLibraryDataStorage.AllLoadedSeasonalAnimeItems = new List<AnimeItemAbstraction>();
                }
                // The first page was already put on screen by the progressive render, so the full
                // result continues that list instead of starting a fresh one and blanking the grid
                // for a moment before repainting the same cards.
                if (_seasonFirstPageShown && WorkMode == AnimeListWorkModes.SeasonalAnime)
                {
                    target = _animeLibraryDataStorage.AllLoadedSeasonalAnimeItems;
                    _seasonFirstPageShown = false;
                }
                source = _animeLibraryDataStorage.AllLoadedAuthAnimeItems.Count > 0 ? _animeLibraryDataStorage.AllLoadedAuthAnimeItems : new List<AnimeItemAbstraction>();

            }

            AppendSeasonRows(data, source, target, Settings.SelectedApiType == ApiType.Mal);

            _fetchingSeasonal = false;
            _isPageExtension = page > 1;
            RefreshList();
            LoadError = null;
            LoadErrorVisibility = false;
        }

        private bool _seasonFirstPageShown;

        /// <summary>
        ///     Paints the first page of a season before the rest of it has arrived.
        /// </summary>
        /// <remarks>
        ///     Runs on a worker, so everything that touches a collection the grid binds to has to be
        ///     marshalled back. It deliberately uses the same row mounting as the full path: two
        ///     builders would drift, and the symptom of that drift is a list that changes its mind when
        ///     the remaining pages land.
        /// </remarks>
        private Task ShowFirstSeasonPageAsync(List<SeasonalAnimeData> firstPage, int generation,
            CancellationToken cancellationToken)
        {
            if (firstPage == null || firstPage.Count == 0)
                return Task.CompletedTask;

            try
            {
                ResourceLocator.DispatcherAdapter.Run(() =>
                {
                    // The season that asked for this page is no longer the one on screen, so painting
                    // it would overwrite the newer list with a superseded one.
                    if (WorkMode != AnimeListWorkModes.SeasonalAnime ||
                        generation != _seasonGeneration ||
                        cancellationToken.IsCancellationRequested)
                        return;
                    var target = _animeLibraryDataStorage.AllLoadedSeasonalAnimeItems =
                        new List<AnimeItemAbstraction>();
                    var firstPageSource = _animeLibraryDataStorage.AllLoadedAuthAnimeItems.Count > 0
                        ? _animeLibraryDataStorage.AllLoadedAuthAnimeItems
                        : null;
                    AppendSeasonRows(firstPage, firstPageSource, target, Settings.SelectedApiType == ApiType.Mal);
                    _seasonFirstPageShown = true;
                    Loading = false;
                    RefreshList();
                });
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeList", "MALPLUS season first page failed: " + ex.Message);
            }
            return Task.CompletedTask;
        }

        /// <summary>
        ///     Turns fetched rows into the abstractions the grid binds to, in place.
        /// </summary>
        /// <remarks>
        ///     Shared by the full fetch and by the progressive first page so both produce the same
        ///     cards. A null source is the first-page case, where nothing may be reused.
        /// </remarks>
        private void AppendSeasonRows(IEnumerable<ISeasonalAnimeBaseData> data,
            List<AnimeItemAbstraction> source, List<AnimeItemAbstraction> target, bool updateScore)
        {
            foreach (var animeData in data)
            {
                try
                {
                    if (WorkMode == AnimeListWorkModes.SeasonalAnime && Settings.SelectedApiType == ApiType.Mal)
                        //seasonal anme comes with mal score, we don't want to polute hummingbird data
                        DataCache.RegisterVolatileData(animeData.Id, new VolatileDataCache
                        {
                            DayOfAiring = animeData.AirDay, GlobalScore = animeData.Score, Genres = animeData.Genres, AirStartDate = animeData.AirStartDate == AnimeItemViewModel.InvalidStartEndDate ? null : animeData.AirStartDate
                        });
                    // Seasonal always builds its own view. Every other mode here reuses the one already
                    // in the user's library so the card keeps the local progress and notes, and that
                    // reuse is what broke Seasonal:
                    //
                    //  - the reused AnimeItemViewModel is the SAME instance the grid already holds, so
                    //    clearing and re-adding the collection handed the recycled cell back its own
                    //    stale data. Only the anime that were new looked right, which is what made it
                    //    read as "some of them do not update".
                    //  - UpdateWithSeasonData only refreshes the score and the episode label. Title,
                    //    poster and episode count came from whichever season first created the view,
                    //    so an anime airing in two seasons kept the older one's title and image.
                    //
                    // Cost: the card shows that season's numbers and the local progress is not shown on
                    // this panel. The library itself is untouched, and Top Anime is left alone because
                    // its cards never move between panels while Seasonal does.
                    if (WorkMode == AnimeListWorkModes.SeasonalAnime ||
                        WorkMode == AnimeListWorkModes.TopAnime ||
                        WorkMode == AnimeListWorkModes.TopManga ||
                        source == null)
                    {
                        // On a page extension the target already holds the
                        // earlier pages (the query returns them cumulative).
                        // Skip rows that are already mounted instead of
                        // building a second abstraction+VM for them: that
                        // rebuild was the per-page UI stall.
                        if (target.Any(a => a.Id == animeData.Id || (a.MalId != 0 && a.MalId == animeData.Id)))
                            continue;
                        AnimeItemAbstraction libraryItem = null;
                        if (source != null)
                        {
                            libraryItem = Settings.SelectedApiType == ApiType.Mal
                                ? source.FirstOrDefault(item => item.Id == animeData.Id)
                                : source.FirstOrDefault(item => item.MalId == animeData.Id);
                        }
                        var abs = new AnimeItemAbstraction(
                            animeData as SeasonalAnimeData,
                            WorkMode != AnimeListWorkModes.TopManga && WorkMode != AnimeListWorkModes.MangaAdapted,
                            libraryItem?.EntryData,
                            libraryItem?.Auth ?? false);
                        abs.Index = animeData.Index;
                        target.Add(abs);
                        if (WorkMode == AnimeListWorkModes.TopAnime || WorkMode == AnimeListWorkModes.TopManga)
                            abs.ViewModel.EnableRank();
                        continue;
                    }

                    AnimeItemAbstraction abstraction = null;
                    if (Settings.SelectedApiType == ApiType.Mal)
                        abstraction = source.FirstOrDefault(item => item.Id == animeData.Id);
                    else
                        abstraction = source.FirstOrDefault(item => item.MalId == animeData.Id);
                    // The same entry can arrive on a later page, and re-adding it is what
                    // multiplied the cards two-, three-, even four-fold. Top manga/anime merge
                    // every already loaded page into whatever comes back, so the panel has to
                    // hold each id once.
                    if (target.Any(a => a.Id == animeData.Id || (a.MalId != 0 && a.MalId == animeData.Id)))
                        continue;
                    if (abstraction == null)
                        target.Add(new AnimeItemAbstraction(animeData as SeasonalAnimeData, WorkMode != AnimeListWorkModes.TopManga && WorkMode != AnimeListWorkModes.MangaAdapted));
                    else
                    {
                        //AnimeAirDay
                        //if(animeData.AirDay != -1)
                        //    abstraction.AirDay = animeData.AirDay;
                        if (updateScore)
                            abstraction.GlobalScore = animeData.Score;
                        abstraction.Index = animeData.Index;
                        abstraction.ViewModel.UpdateWithSeasonData(animeData as SeasonalAnimeData, updateScore);
                        target.Add(abstraction);
                    }

                    // The rank chip is for Top Anime alone. Set here, on the abstraction that was just
                    // added, rather than from the grid: the view model is created lazily the first time
                    // something reads it, so enabling it later would be too late for a cell that had
                    // already bound an empty rank.
                    if (WorkMode == AnimeListWorkModes.TopAnime || WorkMode == AnimeListWorkModes.TopManga)
                        target[target.Count - 1].ViewModel.EnableRank();
                }
                catch (Exception)
                {
                    // wat
                }
            }
        }

        /// <summary>
        ///     What to call this panel in a message, which is not always a season.
        /// </summary>
        /// <remarks>
        ///     The empty-list message is shown by every one of these panels and only Seasonal has a
        ///     season to name. Naming the others after CurrentSeason meant every Top filter reported
        ///     the same placeholder word, which is how "Could not load Airing" came up for all of them.
        /// </remarks>
        private string PanelName()
            => WorkMode switch
            {
                AnimeListWorkModes.SeasonalAnime => CurrentSeason?.Name ?? "this season",
                AnimeListWorkModes.TopAnime => TopAnimeWorkMode.ToString(),
                AnimeListWorkModes.TopManga => MangaTopWorkMode.ToString(),
                // Read straight off the enum rather than through the query's display helper: naming
                // the failure does not need the prose label, and reaching for that type here does not
                // compile from inside this file.
                AnimeListWorkModes.MangaAdapted => MangaAdaptedWorkMode.ToString(),
                AnimeListWorkModes.AnimeByGenre => Genre.ToString(),
                AnimeListWorkModes.AnimeByStudio => Studio.ToString(),
                _ => "this list"
            };

        /// <summary>
        ///     Fills <see cref="SeasonSelection" /> from the Tenrai seasons index, once. It already ran
        ///     as part of the seasonal init, so the page only calls this when the picker is opened on a
        ///     list that has not been through it, which costs one cached request rather than one per
        ///     open.
        /// </summary>
        public Task PopulateSeasonSelectionAsync()
            => LoadSeasonSelection(false);

        private async Task LoadSeasonSelection(bool setDefaultSeason)
        {
            if (WorkMode != AnimeListWorkModes.SeasonalAnime || SeasonSelection.Count != 0)
                return;

            SeasonSelection.Clear();
            SeasonYears.Clear();
            SeasonYears.Add(DateTime.UtcNow.Year.ToString());
            var currentSeasonName = $"{GetCurrentSeasonName()} {DateTime.UtcNow.Year}";
            try
            {
                var (items, _) = await TenraiClient.GetPaginatedAsync("seasons");

                foreach (var s in items.Take(3))
                {
                    var year = s.GetProperty("year").GetInt32();
                    var yearStr = year.ToString();
                    if (!SeasonYears.Contains(yearStr))
                        SeasonYears.Add(yearStr);
                    var seasons = s.GetProperty("seasons");
                    foreach (var yearSeason in seasons.EnumerateArray())
                    {
                        var seasonStr = yearSeason.GetString();
                        SeasonSelection.Add(new AnimeSeason
                        {
                            Name = $"{CapitalizeSeason(seasonStr)} {year}",
                            Year = year,
                            Season = seasonStr switch
                            {
                                "winter" => Season.Winter,
                                "spring" => Season.Spring,
                                "summer" => Season.Summer,
                                "fall" => Season.Fall,
                                _ => Season.Fall
                            }
                        });
                    }
                }
            }
            catch (Exception)
            {
            }

            if (SeasonSelection.Count == 0)
            {
                var currentYear = DateTime.UtcNow.Year;
                foreach (var seasonStr in new[] { "winter", "spring", "summer", "fall" })
                    SeasonSelection.Add(new AnimeSeason
                    {
                        Name = $"{CapitalizeSeason(seasonStr)} {currentYear}",
                        Year = currentYear,
                        Season = seasonStr switch
                        {
                            "winter" => Season.Winter,
                            "spring" => Season.Spring,
                            "summer" => Season.Summer,
                            _ => Season.Fall
                        }
                    });
            }

            var ordered = SeasonSelection
                .OrderByDescending(s => s.Year)
                .ThenByDescending(s => SeasonRank(s.Season))
                .ToList();
            SeasonSelection.Clear();
            foreach (var season in ordered)
            {
                season.IsCurrentSeason = season.Name == currentSeasonName;
                SeasonSelection.Add(season);
            }

            SeasonYears.Sort();
            SeasonYears.Reverse();

            var currSeasonIndex = SeasonSelection.FindIndex(s => s.Name == currentSeasonName);

            if (setDefaultSeason && currSeasonIndex != -1)
            {
                CurrentSeason = SeasonSelection[currSeasonIndex];
                _seasonalUrlsSelectedIndex = currSeasonIndex;
                RaisePropertyChanged(() => SeasonalUrlsSelectedIndex);
            }
        }

        private static string CapitalizeSeason(string season)
        {
            if (string.IsNullOrEmpty(season))
                return season;
            return char.ToUpperInvariant(season[0]) + season.Substring(1);
        }

        private static string GetCurrentSeasonName()
        {
            return DateTime.UtcNow.Month switch
            {
                <= 3 => "Winter",
                <= 6 => "Spring",
                <= 9 => "Summer",
                _ => "Fall"
            };
        }

        private static int SeasonRank(Season season)
        {
            return season switch
            {
                Season.Winter => 0,
                Season.Spring => 1,
                Season.Summer => 2,
                Season.Fall => 3,
                _ => 3
            };
        }
    }
}

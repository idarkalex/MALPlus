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
        private async void LoadMore()
        {
            // Single flight. This is async void driven by scroll events, so several copies run at once
            // and each one advances the page counter on its own: the log showed the panel walking
            // 1, 2, 6, 10, 12 within milliseconds while the fetches themselves were all refused by the
            // in-progress guard further down. The pages were burned without a single row arriving,
            // which is what the "stops at fifty" and "stops at seventy five" reports were.
            //
            // Re-entrant calls are dropped rather than queued: the one already running will bring in
            // everything it was asked for, and the scroll fires again the moment it lands.
            if (_loadingMore)
                return;
            _loadingMore = true;
            try
            {
                await LoadMoreCore();
            }
            finally
            {
                _loadingMore = false;
            }
        }

        private bool _loadingMore;

        public bool HasQueuedItems => _animeItemsSet != null && _animeItemsSet.Count > 0;

        private async Task LoadMoreCore()
        {
            if (_animeItemsSet.Count > 0)
            {
                var countSw = Stopwatch.StartNew();
                var count = Math.Max(36, GetGridItemsToLoad());
                var items = _animeItemsSet.Take(count).ToList();
                _animeItemsSet.RemoveRange(0, items.Count);
                var loadVmSw = Stopwatch.StartNew();
                var loadVms = items.Select(item => item.ViewModel).ToList();
                var loadVmMs = loadVmSw.ElapsedMilliseconds;
                AnimeItems.AppendRange(loadVms);
                if (countSw.ElapsedMilliseconds > 20)
                    CoreLog.Warn("Perf", $"list-loadmore total={countSw.ElapsedMilliseconds}ms vmCreate={loadVmMs}ms take={items.Count} queueNow={_animeItemsSet.Count} mode={DisplayMode}");
                PrefetchAirTimesAsync();
                ScheduleQueuedViewModelPrebuild();
                return;
            }

            if (!CanLoadMore || CurrentPage >= MaxPage)
            {
                CanLoadMore = false;
                return;
            }
            var prevCount = AnimeItems.Count + _animeItemsSet.Count;

            // Pull a screenful at a time rather than a page at a time. A page of the top lists is
            // twenty-five rows, and requesting them one by made the panel feel jerky because the load
            // finished before the scroll stopped. Loading several pages per threshold meant the grid
            // had content to show while the next request was still being decided.
            var added = 0;
            var iterations = 0;
            const int FullPage = 25;
            CoreLog.Info("AnimeList", $"loadmore-fetch start mode={WorkMode} page={CurrentPage} items={AnimeItems.Count} queue={_animeItemsSet.Count} fetching={_fetchingSeasonal}");
            while (CanLoadMore && CurrentPage < MaxPage && added < FullPage * 2 && iterations < 4)
            {
                // FetchSeasonalData silently no-ops while another fetch is
                // running. Advancing the counter anyway burned pages: the
                // loop walked 2,3,4... over zero rows and the panel stopped
                // at twenty five with the counter past the data. Stop here;
                // the in-flight fetch lands and the next scroll retries.
                if (_fetchingSeasonal)
                {
                    CoreLog.Info("AnimeList", $"loadmore-fetch deferred (fetch in flight) mode={WorkMode} page={CurrentPage}");
                    break;
                }
                CurrentPage++;
                await FetchSeasonalData(true, CurrentPage);
                CoreLog.Info("AnimeList", $"loadmore-fetch page={CurrentPage} items={AnimeItems.Count} queue={_animeItemsSet.Count} canLoadMore={CanLoadMore}");
                var nowCount = AnimeItems.Count + _animeItemsSet.Count;
                added += Math.Max(0, nowCount - prevCount);
                prevCount = nowCount;
                iterations++;
            }
            CanLoadMore = CurrentPage < MaxPage &&
                          WorkMode.GetAttribute<EnumUtilities.AnimeListWorkModeEnumMember>().AllowLoadingMore;
        }

        /// <summary>
        ///     How deep the paginated panels may go.
        /// </summary>
        /// <remarks>
        ///     Twelve pages, roughly three hundred rows against a source that answers twenty five to
        ///     a page. Past that the append made the grid grow too tall and it started blocking. The
        ///     General ranking alone has a thousand one hundred and nine pages, so this is a chosen
        ///     stopping point rather than the end of the data.
        ///     <para>
        ///     Pages are only read as the user scrolls, so this bounds how far they can scroll and not
        ///     what gets downloaded: nothing is fetched until the list asks for the next page.
        ///     </para>
        /// </remarks>
        internal const int MaxPage = 12;

        public void UpdateGridItemWidth(Tuple<Tuple<double,double>, Tuple<double, double>> args)
        {
            //prevwirdth - curr width || prevHeight - currHeight
            if(args.Item1.Item1 - args.Item1.Item2 < -600 || args.Item2.Item1 - args.Item2.Item2 < -350)
                if(AreThereItemsWaitingForLoad)
                    RefreshList();
            if (DisplayMode == AnimeListDisplayModes.IndefiniteList)
                RaisePropertyChanged(() => ListItemGridWidth);
        }

        private bool WasPreviousQuery
        {
            get { return _wasPreviousQuery; }
            set
            {
                _wasPreviousQuery = value;
                RaisePropertyChanged(() => CanLoadMore);
            }
        }

        /// <summary>
        ///     This method is fully responsible for preparing the view.
        ///     Depending on display mode it distributes items to right containers.
        /// </summary>
        private void UpdatePageSetup()
        {
            _pageSetupGeneration++;
            // Clear the collection the grid is already bound to instead of handing it a brand
            // new one. Replacing ItemsSource tears down and rebuilds every cell, and while a
            // refresh was doing that a stray card with no poster appeared at the end of the
            // grid and then vanished when the rebuild finished.
            // Only clear when what is already on screen is NOT the head of the queue about to be drained.
            // A paginated panel hands over the whole list every time a page lands, so the rows already
            // drawn sit at the head of the queue. Clearing and re-draining them is what the grid read
            // as a full reload: the adapter is dropped and every visible cell is rebuilt, which is the
            // flash over posters that had not changed. Skipping them appends only the new rows.
            //
            // Verified against the queue rather than a flag, so it cannot be wrong about the list
            // state: a refresh, a different panel or a different filter all fail the comparison and
            // take the original clear-and-rebuild path exactly as before.
            var queued = _animeItemsSet;
            var skip = 0;
            bool isPaginatedMode = WorkMode.GetAttribute<EnumUtilities.AnimeListWorkModeEnumMember>().AllowLoadingMore;
            bool replaceInsteadOfClear = false;
            if (AnimeItems == null)
            {
                AnimeItems = new SmartObservableCollection<AnimeItemViewModel>();
            }
            else if (!_drainWholeList && isPaginatedMode && AnimeItems.Count > 0 && queued.Count >= AnimeItems.Count)
            {
                int mismatch = -1;
                for (var i = 0; i < AnimeItems.Count; i++)
                {
                    if (AnimeItems[i].Id != queued[i].Id)
                    {
                        mismatch = i;
                        break;
                    }
                }
                if (mismatch < 0)
                {
                    skip = AnimeItems.Count;
                }
                else
                {
                    CoreLog.Info("AnimeList", $"extension-prefix-failed mode={WorkMode} drawn={AnimeItems.Count} queued={queued.Count} mismatch={mismatch} drawnId={AnimeItems[mismatch].Id} queuedId={queued[mismatch].Id} firstDrawn={AnimeItems[0].Id} firstQueued={queued[0].Id}");
                    _drainWholeList = true;
                    replaceInsteadOfClear = true;
                }
            }
            else
            {
                replaceInsteadOfClear = true;
            }
            _lastOffset = 0;
            RaisePropertyChanged(() => DisplayMode);
            var minItems = GetGridItemsToLoad();
            if (CurrentIndexPosition == LastIndexPositionOnRefresh)
                // Counted before the drain, and only for a rebuild. While extending, the arithmetic
                // included the rows already on screen and pointed past the end of the list, so the
                // grid was asked to scroll into a row that does not exist and lost its position.
                CurrentIndexPosition = skip > 0 ? -1 : _animeItemsSet.Count + AnimeItems.Count - 1;
            minItems = minItems < 48 ? 48 : minItems;
            var minimumIndex = CurrentIndexPosition == -1
                ? minItems
                : CurrentIndexPosition + 1 <= minItems ? minItems : CurrentIndexPosition + 1;
            // A refresh hands over the complete list, so leaving part of it queued only made
            // the grid show a shorter list and then grow it back, which is what pushed the
            // last card into view for a moment on every pull to refresh.
            if (_drainWholeList)
                minimumIndex = _animeItemsSet.Count;
            // While extending, the rows already drawn are skipped rather than taken again, and
            // everything the page brought is drained at once so the next page can start fetching.
            if (skip > 0)
                minimumIndex = _animeItemsSet.Count;
            var allItems = _animeItemsSet.Count;
            var toTake = skip > 0 ? queued.Skip(skip) : queued.Take(minimumIndex);
            switch (DisplayMode)
            {
                case AnimeListDisplayModes.IndefiniteCompactList:
                case AnimeListDisplayModes.IndefiniteList:
                case AnimeListDisplayModes.IndefiniteGrid:
                    var vmsToAdd = toTake.Select(abstraction => abstraction.ViewModel).ToList();
                    if (replaceInsteadOfClear)
                        AnimeItems.ReplaceRange(vmsToAdd);
                    else
                        AnimeItems.AddRange(vmsToAdd);
                    _animeItemsSet = skip > 0
                        ? new List<AnimeItemAbstraction>()
                        : queued.Skip(minimumIndex).ToList();
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
            RaisePropertyChanged(() => AnimeItems);
            AddScrollHandler();
            PrefetchAirTimesAsync();
            if (CurrentIndexPosition != -1)
            {
                try
                {
                    ScrollIntoViewRequested?.Invoke(AnimeItems[CurrentIndexPosition]);
                }
                catch (Exception)
                {
                    //no index
                }
                CurrentIndexPosition = -1;
            }
            ViewModelLocator.GeneralMain.ScrollToTopButtonVisibility = CurrentIndexPosition > minItems;
            // While the list is only growing, CurrentPage belongs to LoadMore and must not be
            // recomputed here. It was derived from the size of the queue, which while extending no
            // longer grows the way the formula assumes: the counter kept reading back the page it had
            // already fetched, LoadMore asked for that same page again, got the rows it already had,
            // and the list stopped where it was (observed at two hundred rows, eight pages).
            if (skip == 0)
                CurrentPage = (int) Math.Ceiling((double) allItems /
                                                 (WorkMode == AnimeListWorkModes.AnimeByGenre ||
                                                  WorkMode == AnimeListWorkModes.AnimeByStudio
                                                     ? ItemsPerGenereStudioPage
                                                     : ItemsPerPage));
            Loading = false;
            _randomedIds = new List<int>();
            _drainWholeList = false;
            ScheduleQueuedViewModelPrebuild();
        }

        private int _pageSetupGeneration;
        private bool _prebuildingQueued;

        /// <summary>
        ///     Creates the queued rows' view models ahead of the scroll, a few per
        ///     frame, instead of constructing each one on the UI thread inside the
        ///     append that the scroll triggered. The abstractions are already local
        ///     (library rows are in memory), so this is pure CPU placement: the first
        ///     fling used to pay every VM construction inline; after this, appends
        ///     are just collection adds of ready-made view models.
        /// </summary>
        private async void ScheduleQueuedViewModelPrebuild()
        {
            if (_prebuildingQueued || _animeItemsSet.Count == 0)
                return;
            _prebuildingQueued = true;
            var generation = _pageSetupGeneration;
            try
            {
                await Task.Delay(120);
                if (generation != _pageSetupGeneration)
                    return;
                var snapshot = _animeItemsSet.ToList();
                for (int i = 0; i < snapshot.Count; i += 8)
                {
                    if (generation != _pageSetupGeneration)
                        return;
                    var end = Math.Min(snapshot.Count, i + 8);
                    for (int j = i; j < end; j++)
                    {
                        // Touching the getter builds and caches the VM on the abstraction.
                        _ = snapshot[j].ViewModel;
                    }
                    if (end < snapshot.Count)
                        await Task.Delay(32);
                }
            }
            catch { }
            finally
            {
                _prebuildingQueued = false;
            }
        }

        /// <summary>
        ///     Asks for the air time of the first rows, so they carry a date before they are scrolled to.
        /// </summary>
        /// <remarks>
        ///     It used to walk the first twelve rows on EVERY page that landed, which meant the same
        ///     dozen titles were re-asked twelve times over while the list grew, and each miss went out
        ///     to the network. That is the stutter: the requests pile up on the same rows while the
        ///     grid is trying to draw. The grid's own warm window already walks the rows as they are
        ///     scrolled, so this only has to seed the very top, and only once per list.
        /// </remarks>
        private bool _airTimesPrefetched;

        private void PrefetchAirTimesAsync()
        {
            if (_airTimesPrefetched)
                return;
            _airTimesPrefetched = true;

            var visible = AnimeItems.Take(12)
                .Where(item => item.ParentAbstraction.RepresentsAnime &&
                               item.Airing &&
                               string.IsNullOrEmpty(item.TimeTillNextAirCache))
                .ToList();
            if (visible.Count == 0)
                return;
            foreach (var item in visible)
                item.RefreshTimeTillNextAirInBackground();
        }
        private int GetGridItemsToLoad()
        {
            if (DimensionsProvider?.ActualHeight < 0 && DimensionsProvider?.ActualWidth < 0)
                return int.MaxValue; //load all
            var width = DimensionsProvider?.ActualWidth ?? 1920;
            var height = DimensionsProvider?.ActualHeight ?? 1080;
            if (width == 0 || height == 0)
            {
                width = 1920;
                height = 1080; //because
            }
            switch (DisplayMode)
            {
                case AnimeListDisplayModes.IndefiniteCompactList:
                    return (int)Math.Ceiling(height / 50) + 2;
                case AnimeListDisplayModes.IndefiniteList:
                    return (int)Math.Ceiling(width / ListItemGridWidth * height / 170) + 2;
                case AnimeListDisplayModes.IndefiniteGrid:
                    return (int)Math.Ceiling(width / 200 * height / 300) + 2; //2 for good measure
                default:
                    throw new ArgumentOutOfRangeException();
            }

        }

        private int _lastOffset;

        /// <summary>
        ///     Moves one screenful from the pending queue into the bound collection.
        ///     The old scroll path appended a single row per trigger and rebuilt the
        ///     remaining queue with Skip().ToList() on every scroll event: on the
        ///     big ALL queue that is an O(N) copy per ~100dp travelled plus an
        ///     adapter Reset per row, which is exactly the first-scroll stutter.
        ///     AppendRange keeps realized cells alive instead of resetting them.
        /// </summary>
        private void AppendQueuedItems(int wanted)
        {
            if (_animeItemsSet.Count == 0 || wanted <= 0)
                return;
            var totalSw = Stopwatch.StartNew();
            var take = Math.Min(wanted, _animeItemsSet.Count);
            var items = _animeItemsSet.GetRange(0, take);
            _animeItemsSet.RemoveRange(0, take);
            var vmSw = Stopwatch.StartNew();
            var vms = items.Select(abstraction => abstraction.ViewModel).ToList();
            var vmMs = vmSw.ElapsedMilliseconds;
            AnimeItems.AppendRange(vms);
            if (totalSw.ElapsedMilliseconds > 20)
                CoreLog.Warn("Perf", $"list-append total={totalSw.ElapsedMilliseconds}ms vmCreate={vmMs}ms take={take} queueNow={_animeItemsSet.Count} mode={DisplayMode}");
        }

        /// <summary>
        ///     Event handler for event fired by one of two scroll viewrs in List and Grid view mode.
        ///     It loads more items as user is scroling further.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        public void IndefiniteScrollViewerOnViewChanging(double finalVerticalOffset)
        {
            var offset = (int)finalVerticalOffset;
            ViewModelLocator.GeneralMain.ScrollToTopButtonVisibility = offset > 300 ? true : false;
            if (_animeItemsSet.Count == 0)
                return;
            //Depending on display mode we load more or less items.
            //This is the place where offset thresholds are defined
            if (offset - _lastOffset >
                (DisplayMode == AnimeListDisplayModes.IndefiniteList
                    ? 75
                    : (DisplayMode == AnimeListDisplayModes.IndefiniteCompactList ? 50 : 100)) ||
                (DisplayMode == AnimeListDisplayModes.IndefiniteList && _animeItemsSet.Count == 1) ||
                (DisplayMode == AnimeListDisplayModes.IndefiniteGrid && _animeItemsSet.Count <= 2))
            {
                _lastOffset = offset;
                int itemsCount;
                switch (DisplayMode)
                {
                    case AnimeListDisplayModes.IndefiniteList:
                        itemsCount = (int)DimensionsProvider.ActualWidth/200;
                        AppendQueuedItems(Math.Max(itemsCount, GetGridItemsToLoad()));
                        break;
                    case AnimeListDisplayModes.IndefiniteGrid:
                        itemsCount = (int)DimensionsProvider.ActualWidth / 160;
                        AppendQueuedItems(Math.Max(itemsCount, GetGridItemsToLoad()));
                        break;
                    case AnimeListDisplayModes.IndefiniteCompactList:
                        itemsCount = (int)DimensionsProvider.ActualHeight / 50;
                        AppendQueuedItems(Math.Max(itemsCount, GetGridItemsToLoad()));
                        break;
                }
            }
        }

        /// <summary>
        ///     Adds handler to scroll viewer provided by view.
        /// </summary>
        private void AddScrollHandler()
        {
            if (!CanAddScrollHandler || _scrollHandlerAdded)
                return;
            _lastOffset = 0; //we are resseting this because we ARE on the very to of the list view when adding handler
            _scrollHandlerAdded = true;
            try
            {
                AddScrollHandlerRequest?.Invoke();
            }
catch (Exception)
                        {
                            //we didn't get scroll handler -> add all items
                            AnimeItems.AddRange(_animeItemsSet.Select(abstraction => abstraction.ViewModel));
                            _animeItemsSet.Clear();
                        }
        }

        /// <summary>
        ///     Scrolls to top of current indefinite scroll viewer.
        /// </summary>
        public  void ScrollToTop()
        {
            ScrollToTopRequest?.Invoke();
        }
    }
}

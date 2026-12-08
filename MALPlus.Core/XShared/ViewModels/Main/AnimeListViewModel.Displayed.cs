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
        public bool PanelFilterActive => !string.IsNullOrWhiteSpace(_panelFilter);

        /// <summary>True when a filter is on and it matched nothing, so the notice can be shown.</summary>
        public bool PanelFilterEmpty => PanelFilterActive && DisplayedItems.Count == 0;

        public void EnsureDisplayedSynced()
        {
            if (_animeItems != null && _animeItems.Count > 0 && DisplayedItems.Count == 0 && !PanelFilterActive)
                RebuildDisplayedItems();
        }

        private void OnSourceItemsChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            // Fast path for the overwhelmingly common case while scrolling a
            // library list: no panel filter and the source only grew at the tail
            // (the drain path appends one item at a time). Rebuilding the whole
            // displayed list per Add re-ran the prefix scan over every row and
            // ReplaceRange'd/Reset the grid adapter on each append — the whole
            // visible grid repainting several times per fling. Append the new
            // tail directly instead; anything else falls through to the rebuild.
            //
            // The tail is taken from the notification itself, not from a prefix
            // comparison: once the queue is fully drained, DisplayedItems is no
            // longer a prefix of the source (it holds every row, the source
            // keeps growing past it), and a prefix gate sent every further append
            // down the full-rebuild path with a ReplaceRange Reset per batch.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add &&
                e.NewItems != null && e.NewItems.Count > 0 &&
                string.IsNullOrEmpty(_panelFilter) &&
                _animeItems != null &&
                DisplayedItems.Count <= _animeItems.Count &&
                e.NewStartingIndex == DisplayedItems.Count)
            {
                var additions = new List<AnimeItemViewModel>(e.NewItems.Count);
                foreach (var item in e.NewItems)
                {
                    if (item is AnimeItemViewModel vm)
                        additions.Add(vm);
                }
                if (additions.Count == e.NewItems.Count)
                {
                    if (DisplayedItems.Count == 0)
                        DisplayedItems.AddRange(additions);
                    else
                        DisplayedItems.AppendRange(additions);
                    RaisePropertyChanged(() => PanelFilterEmpty);
                    return;
                }
            }

            RebuildDisplayedItems();
        }

        private void RebuildDisplayedItems()
        {
            try
            {
                var source = _animeItems;
                var filter = _panelFilter?.Trim() ?? "";

                if (string.IsNullOrEmpty(filter) && source != null && IsUnchangedPrefixOf(source))
                {
                    var tail = source.Count - DisplayedItems.Count;
                    if (tail > 0)
                    {
                        var additions = new List<AnimeItemViewModel>(tail);
                        for (int i = DisplayedItems.Count; i < source.Count; i++)
                            additions.Add(source[i]);
                        if (DisplayedItems.Count == 0)
                            DisplayedItems.AddRange(additions);
                        else
                            DisplayedItems.AppendRange(additions);
                    }
                    RaisePropertyChanged(() => PanelFilterEmpty);
                    return;
                }

                // Materialised, because the prefix check below needs to compare entry by entry and
                // because a lazily filtered sequence cannot be walked twice.
                var matches = new List<AnimeItemViewModel>();
                if (source != null)
                {
                    if (string.IsNullOrEmpty(filter))
                        matches.AddRange(source);
                    else
                        matches.AddRange(source.Where(item => item != null &&
                                                            (item.Title ?? "").IndexOf(filter,
                                                                StringComparison.OrdinalIgnoreCase) >= 0));
                }

                // When the list has only GREW, the rows on screen are exactly the head of what is
                // wanted, and the tail is all that is new. Clearing and re-adding the whole thing in
                // that case is what the grid read as a reload: it drops its adapter and rebuilds
                // every visible cell, which is the flash at the end of the panel.
                //
                // The check is made against what is actually there rather than against a flag, so it
                // cannot be wrong about the list state: a removal, a re-order, a different filter or
                // a different panel all fail the comparison and take the full rebuild below, exactly
                // as before.
                if (IsUnchangedPrefixOf(matches))
                {
                    var tail = matches.Count - DisplayedItems.Count;
                    if (tail > 0)
                    {
                        var additions = matches.Skip(DisplayedItems.Count).ToList();
                        if (DisplayedItems.Count == 0)
                            DisplayedItems.AddRange(additions);
                        else
                            DisplayedItems.AppendRange(additions);
                    }
                    RaisePropertyChanged(() => PanelFilterEmpty);
                    return;
                }

                DisplayedItems.ReplaceRange(matches);
                RaisePropertyChanged(() => PanelFilterEmpty);
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeList", "MALPLUS panel filter failed: " + ex.Message);
            }
        }

        /// <summary>
        ///     The rows a root tab shows before it is the live one. Both root list pages are backed by
        ///     this same view model, so the page that is off screen would otherwise paint the live
        ///     tab's collection: dragging Anime towards Manga showed the anime list on both pages.
        ///     The snapshot is the other mode's own library, filtered exactly like a bare root reset
        ///     leaves it (Watching), which is what the drag is previewing.
        /// </summary>
        public IReadOnlyList<AnimeItemViewModel> GetLibraryPreview(bool manga)
        {
            var source = manga
                ? _animeLibraryDataStorage.AllLoadedMangaItemAbstractions
                : _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions;

            if (source.Count == 0)
            {
                var authSource = manga
                    ? _animeLibraryDataStorage.AllLoadedAuthMangaItems
                    : _animeLibraryDataStorage.AllLoadedAuthAnimeItems;
                if (authSource != null && authSource.Count > 0)
                    source = authSource;
            }

            var targetMode = manga ? AnimeListWorkModes.Manga : AnimeListWorkModes.Anime;
            SortOptions sortOption;
            bool sortDescending;

            if (Settings.IndividualSortPerList)
            {
                if (Settings.TryGetPerListSort(manga, AnimeStatus.Watching, out var pOpt, out var pDesc))
                {
                    sortOption = pOpt;
                    sortDescending = pDesc;
                }
                else
                {
                    sortOption = ResolveDefaultSortOrder(manga);
                    sortDescending = ResolveDefaultSortDescending(sortOption, manga);
                }
            }
            else
            {
                if (SortOption != SortOptions.SortNothing)
                {
                    sortOption = SortOption;
                    sortDescending = SortDescending;
                }
                else
                {
                    sortOption = ResolveDefaultSortOrder(manga);
                    sortDescending = ResolveDefaultSortDescending(sortOption, manga);
                }
            }

            if (source.Count > 0)
            {
                var filtered = source
                    .Where(item => item != null &&
                                   (item.MyStatus == AnimeStatus.Watching || item.IsRewatching));

                return ApplySorting(filtered, sortOption, sortDescending, targetMode)
                    .Select(item => item.ViewModel)
                    .ToList();
            }

            var snapshot = manga ? _previewMangaSnapshot : _previewAnimeSnapshot;
            if (snapshot != null && snapshot.Count > 0)
            {
                var items = snapshot.Select(vm => vm.ParentAbstraction).Where(a => a != null);
                return ApplySorting(items, sortOption, sortDescending, targetMode)
                    .Select(item => item.ViewModel)
                    .ToList();
            }

            return Array.Empty<AnimeItemViewModel>();
        }

        private IReadOnlyList<AnimeItemViewModel> _previewAnimeSnapshot;
        private IReadOnlyList<AnimeItemViewModel> _previewMangaSnapshot;
        private bool _previewAnimeLoading;
        private bool _previewMangaLoading;

        public event Action PreviewLibraryChanged;

        public void InvalidatePreviews()
        {
            _previewAnimeSnapshot = null;
            _previewMangaSnapshot = null;
            LibraryVersion++;
            try
            {
                ResourceLocator.DispatcherAdapter?.Run(() => PreviewLibraryChanged?.Invoke());
            }
            catch
            {
                PreviewLibraryChanged?.Invoke();
            }
        }

        public void ResetData()
        {
            _prevWorkMode = (AnimeListWorkModes)(-1);
            _prevListSource = null;
            _prevStatus = -1;
            _displayedMode = (AnimeListWorkModes)(-1);
            _displayedStatus = -1;
            _animeItemsSet = new List<AnimeItemAbstraction>();
            AnimeItems = new SmartObservableCollection<AnimeItemViewModel>();
            DisplayedItems.Clear();
            InvalidatePreviews();
        }

        /// <summary>
        ///     Loads the mode whose own list has never been fetched, so the tab a drag previews is
        ///     not an empty page. Read only: the snapshot never writes the storage nor the shared
        ///     collections, so it cannot race the live page's fetch.
        /// </summary>
        public void EnsurePreviewLibraryLoaded(bool manga)
        {
            if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
                return;

            var loaded = manga
                ? _animeLibraryDataStorage.AllLoadedMangaItemAbstractions.Count > 0
                : _animeLibraryDataStorage.AllLoadedAnimeItemAbstractions.Count > 0;
            if (loaded)
                return;

            if (manga ? _previewMangaLoading : _previewAnimeLoading)
                return;
            if (manga)
                _previewMangaLoading = true;
            else
                _previewAnimeLoading = true;

            _ = Task.Run(async () =>
            {
                try
                {
                    var mode = manga ? AnimeListWorkModes.Manga : AnimeListWorkModes.Anime;
                    var data = await DataCache.RetrieveDataForUser(Credentials.UserName, mode);
                    if (data == null || data.Count == 0)
                        data = await new LibraryListQuery(Credentials.UserName, mode).GetLibrary(false);
                    if (data == null || data.Count == 0)
                        return;

                    var readOnlyManga = Settings.SelectedApiType == ApiType.Mal;
                    SortOptions sortOption;
                    bool sortDescending;
                    if (Settings.IndividualSortPerList)
                    {
                        if (Settings.TryGetPerListSort(manga, AnimeStatus.Watching, out var pOpt, out var pDesc))
                        {
                            sortOption = pOpt;
                            sortDescending = pDesc;
                        }
                        else
                        {
                            sortOption = ResolveDefaultSortOrder(manga);
                            sortDescending = ResolveDefaultSortDescending(sortOption, manga);
                        }
                    }
                    else
                    {
                        if (SortOption != SortOptions.SortNothing)
                        {
                            sortOption = SortOption;
                            sortDescending = SortDescending;
                        }
                        else
                        {
                            sortOption = ResolveDefaultSortOrder(manga);
                            sortDescending = ResolveDefaultSortDescending(sortOption, manga);
                        }
                    }

                    var filtered = data
                        .Select(item => manga
                            ? new AnimeItemAbstraction(readOnlyManga, item as MangaLibraryItemData)
                            : new AnimeItemAbstraction(true, item as AnimeLibraryItemData))
                        .Where(item => item != null &&
                                       (item.MyStatus == AnimeStatus.Watching || item.IsRewatching));

                    var snapshot = ApplySorting(filtered, sortOption, sortDescending, mode)
                        .Select(item => item.ViewModel)
                        .ToList();

                    if (manga)
                        _previewMangaSnapshot = snapshot;
                    else
                        _previewAnimeSnapshot = snapshot;

                    LibraryVersion++;
                    ResourceLocator.DispatcherAdapter.Run(() => PreviewLibraryChanged?.Invoke());
                }
                catch (Exception e)
                {
                    CoreLog.Warn("AnimeList", "Preview library preload failed: " + e.Message);
                }
            });
        }

        /// <summary>
        ///     True when what is already shown is the same run of entries the list now starts with.
        /// </summary>
        /// <remarks>
        ///     Compared on the Mal id, NOT on object identity. The rows are rebuilt on every page:
        ///     the fetch replaces the storage list with a new one and the row builder creates a fresh
        ///     abstraction and a fresh view model for each entry, so the same anime is a different
        ///     object on every page. Comparing references therefore never matched, the list was always
        ///     judged as changed, and the grid was cleared and rebuilt on every page that arrived,
        ///     which is the flash over posters that had not changed. The id is the one thing that
        ///     survives being rebuilt.
        ///     <para>
        ///     Anything that is a genuine change still fails this and takes the full rebuild: a
        ///     different order, a missing entry, a re-filtered list or a different panel.
        ///     </para>
        /// </remarks>
        private bool IsUnchangedPrefixOf(IList<AnimeItemViewModel> wanted)
        {
            if (DisplayedItems.Count > wanted.Count)
                return false;
            for (var i = 0; i < DisplayedItems.Count; i++)
            {
                if (DisplayedItems[i] == null || wanted[i] == null)
                    return false;
                if (DisplayedItems[i].Id != wanted[i].Id)
                    return false;
            }
            return true;
        }

        /// <summary>
        ///     Same test, against the bound collection, for the queue about to be drained.
        /// </summary>
        /// <remarks>
        ///     The rows on screen and the rows queued come from the same rebuild, so their view models
        ///     are as different from each other as they are from the previous page. Same reason as
        ///     above: the Mal id is what identifies the entry.
        /// </remarks>
        private bool AreDrawnRowsTheHeadOf(List<AnimeItemViewModel> queued)
        {
            if (AnimeItems.Count > queued.Count)
                return false;
            for (var i = 0; i < AnimeItems.Count; i++)
            {
                if (AnimeItems[i] == null || queued[i] == null)
                    return false;
                if (AnimeItems[i].Id != queued[i].Id)
                    return false;
            }
            return true;
        }

        public SmartObservableCollection<AnimeItemViewModel> AnimeListItems
            => DisplayMode == AnimeListDisplayModes.IndefiniteList ? AnimeItems : null;

        public SmartObservableCollection<AnimeItemViewModel> AnimeGridItems
            => DisplayMode == AnimeListDisplayModes.IndefiniteGrid ? AnimeItems : null;

        public SmartObservableCollection<AnimeItemViewModel> AnimeCompactItems
            => DisplayMode == AnimeListDisplayModes.IndefiniteCompactList ? AnimeItems : null;
    }
}

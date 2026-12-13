using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{
    //this thing begs for refactor

    public class SearchPageViewModel : ViewModelBase
    {
        private readonly HashSet<string> _filters = new HashSet<string>();

        /// <summary>
        ///     Normalised media types currently filtered on. A set, not a single string, because
        ///     several chips can be marked at once and they combine as a union.
        /// </summary>
        private readonly HashSet<string> _selectedTypes = new HashSet<string>(StringComparer.Ordinal);
        public bool _animeSearch; // default to anime
        private string _currrentFilter;
        private bool _directQueryInputVisibility;
        private bool _isFirstVisitGridVisible = true;
        private bool _queryHandler;
        private int _queryGeneration;
        private string _lastLoadedQuery;
        public SearchPageNavigationArgs PrevArgs;
        public string PrevQuery;

        public void Init(SearchPageNavigationArgs args)
        {
            PrevArgs = args;
            if (args.ByGenre || args.ByStudio)
            {
                PrevQuery = null;
                EmptyNoticeVisibility = false;
                IsFirstVisitGridVisible = false;
                GenreSelectionGridVisibility = true;
                DirectQueryInputVisibility = false;


                if (args.ByGenre)
                    AvailableSelectionChoices = Enum.GetValues(typeof(AnimeGenreSearch))
                        .Cast<AnimeGenreSearch>()
                        .Where(ContentFilter.AllowsGenre)
                        .Select(val => new SearchChoiceItem(val, FormatGenreLabel(val)))
                        .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
                else
                    EnsureStudiosLoaded();

                return;
            }

            GenreSelectionGridVisibility = false;
            RebuildTypeFilterChips();

            if (_animeSearch != args.Anime || args.ForceQuery)
                PrevQuery = null;
            if (!_queryHandler)
                ViewModelLocator.GeneralMain.OnSearchQuerySubmitted += SubmitQuery;
            _queryHandler = true;
            _currrentFilter = null;
            AnimeSearch = args.Anime;
            EmptyNoticeVisibility = false;
            IsFirstVisitGridVisible = true;
            if (args.DisplayMode == SearchPageDisplayModes.Off)
            {
                ViewModelLocator.NavMgr.ResetOffBackNav();
                DirectQueryInputVisibility = true;
                if (_queryHandler)
                {
                    ViewModelLocator.GeneralMain.OnSearchQuerySubmitted -= SubmitQuery;
                    _queryHandler = false;
                }
            }
            else
            {
                DirectQueryInputVisibility = false;
            }

            if (!string.IsNullOrWhiteSpace(args.Query) &&
                (args.DisplayMode == SearchPageDisplayModes.Main || args.ForceQuery))
            {
                if (args.ForceQuery)
                {
                    PrevQuery = null;
                    if (_lastLoadedQuery == args.Query && (_allAnimeSearchItemViewModels.Count > 0 || _allMangaSearchItemViewModels.Count > 0))
                    {
                        // both tabs already loaded for this query -> instant tab switch, no refetch but refresh current tab
                        IsFirstVisitGridVisible = false;
                        EmptyNoticeVisibility = false;
                        ViewModelLocator.GeneralMain.CurrentSearchQuery = args.Query;
                        InternalQuery = args.Query;
                        PopulateItems();
                        return;
                    }
                }
                ViewModelLocator.GeneralMain.PopulateSearchFilters(_filters);
                SubmitQuery(args.Query);
                if (args.ForceQuery)
                {
                    ViewModelLocator.GeneralMain.CurrentSearchQuery = args.Query;
                    InternalQuery = args.Query;
                }
            }
        LoadRecentSearches();
    }

        public int LastSearchPageIndex { get; set; } = -1;

        public bool? CatalogueIsGenre { get; set; }
        public string ActiveCatalogueTitle { get; set; }
        public int CatalogueScrollPosition { get; set; }
        public int CatalogueScrollOffset { get; set; }

        private string _studioFilterQuery = string.Empty;
        private bool _showAllStudios;
        private CancellationTokenSource _studioFilterCts;
        private List<SearchChoiceItem> _allStudioChoices;
        private List<SearchChoiceItem> _popularStudioChoices;
        private readonly Dictionary<AnimeStudios, SearchChoiceItem> _studioChoiceMap = new();
        private List<SearchChoiceItem> _filteredStudioChoices = new();

        public IReadOnlyList<SearchChoiceItem> AllStudioChoices =>
            (IReadOnlyList<SearchChoiceItem>)_allStudioChoices ?? Array.Empty<SearchChoiceItem>();

        public bool ShowAllStudios
        {
            get => _showAllStudios;
            set
            {
                if (_showAllStudios == value)
                    return;
                _showAllStudios = value;
                RaisePropertyChanged(() => ShowAllStudios);
                RaisePropertyChanged(() => StudioModeToggleText);
                RaisePropertyChanged(() => ShowStudiosFooterButton);
                ScheduleStudioFilter(immediate: true);
            }
        }

        public string StudioModeToggleText => _showAllStudios ? "Popular" : "Show all";

        public bool ShowStudiosFooterButton => !_showAllStudios && string.IsNullOrWhiteSpace(_studioFilterQuery);

        public List<SearchChoiceItem> FilteredStudioChoices
        {
            get => _filteredStudioChoices;
            private set
            {
                _filteredStudioChoices = value ?? new List<SearchChoiceItem>();
                RaisePropertyChanged(() => FilteredStudioChoices);
            }
        }

        public string StudioFilterQuery
        {
            get => _studioFilterQuery;
            set
            {
                var next = value ?? string.Empty;
                if (string.Equals(_studioFilterQuery, next, StringComparison.Ordinal))
                    return;
                _studioFilterQuery = next;
                RaisePropertyChanged(() => StudioFilterQuery);
                RaisePropertyChanged(() => ShowStudiosFooterButton);
                ScheduleStudioFilter(immediate: string.IsNullOrWhiteSpace(next));
            }
        }

        private void EnsureStudiosLoaded()
        {
            if (_allStudioChoices == null)
            {
                var entries = StudioCatalog.GetAll();
                var list = new List<SearchChoiceItem>(entries.Count);
                _studioChoiceMap.Clear();
                foreach (var entry in entries)
                {
                    var item = new SearchChoiceItem(entry.Studio, entry.Name) { MalId = entry.MalId };
                    list.Add(item);
                    _studioChoiceMap[entry.Studio] = item;
                }
                _allStudioChoices = list;
            }

            if (_filteredStudioChoices.Count == 0 || !string.IsNullOrWhiteSpace(_studioFilterQuery))
                ScheduleStudioFilter(immediate: true);
        }

        private void ScheduleStudioFilter(bool immediate)
        {
            _studioFilterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _studioFilterCts = cts;
            var query = _studioFilterQuery;
            var token = cts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate)
                        await Task.Delay(80, token).ConfigureAwait(false);

                    await StudioIconCache.EnsureLocalAssetsReadyAsync().ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        return;

                    List<SearchChoiceItem> filtered;
                    if (string.IsNullOrWhiteSpace(query) && !_showAllStudios)
                    {
                        var popular = await GetOrFetchPopularStudiosAsync().ConfigureAwait(false);
                        filtered = popular.Count > 0
                            ? popular
                            : (_allStudioChoices ?? new List<SearchChoiceItem>()).Take(24).ToList();
                    }
                    else
                    {
                        var matches = StudioCatalog.Search(query);
                        if (token.IsCancellationRequested)
                            return;

                        filtered = new List<SearchChoiceItem>(matches.Count);
                        foreach (var entry in matches)
                        {
                            if (_studioChoiceMap.TryGetValue(entry.Studio, out var choice))
                                filtered.Add(choice);
                        }
                    }

                    if (token.IsCancellationRequested)
                        return;

                    ResourceLocator.DispatcherAdapter.Run(() =>
                    {
                        if (!token.IsCancellationRequested)
                            FilteredStudioChoices = filtered;
                    });
                }
                catch (OperationCanceledException)
                {
                }
            }, token);
        }

        private async Task<List<SearchChoiceItem>> GetOrFetchPopularStudiosAsync()
        {
            if (_popularStudioChoices != null && _popularStudioChoices.Count > 0)
                return _popularStudioChoices;

            var list = new List<SearchChoiceItem>();
            try
            {
                var (items, _) = await TenraiClient.GetPaginatedAsync("producers?order_by=favorites&sort=desc&limit=24").ConfigureAwait(false);
                foreach (var entry in items)
                {
                    if (!entry.TryGetProperty("mal_id", out var idProp) || idProp.ValueKind != System.Text.Json.JsonValueKind.Number)
                        continue;

                    var malId = idProp.GetInt32();
                    if (malId <= 0)
                        continue;

                    var title = ExtractProducerTitle(entry);
                    var count = entry.TryGetProperty("count", out var cntProp) && cntProp.ValueKind == System.Text.Json.JsonValueKind.Number
                        ? cntProp.GetInt32()
                        : 0;
                    var imgUrl = ExtractProducerImageUrl(entry);

                    var studioEnum = (AnimeStudios)malId;
                    if (_studioChoiceMap.TryGetValue(studioEnum, out var existing))
                    {
                        if (count > 0) existing.AnimeCount = count;
                        if (string.IsNullOrEmpty(existing.IconUrl) && !string.IsNullOrEmpty(imgUrl))
                            existing.IconUrl = imgUrl;
                        list.Add(existing);
                    }
                    else if (!string.IsNullOrWhiteSpace(title))
                    {
                        var created = new SearchChoiceItem(studioEnum, title)
                        {
                            MalId = malId,
                            AnimeCount = count
                        };
                        if (!string.IsNullOrEmpty(imgUrl))
                            created.IconUrl = imgUrl;
                        list.Add(created);
                    }
                }
            }
            catch
            {
                // Fall back to local catalog slice when offline.
            }

            if (list.Count > 0)
                _popularStudioChoices = list;

            return list;
        }

        private static string ExtractProducerTitle(System.Text.Json.JsonElement entry)
        {
            if (entry.TryGetProperty("titles", out var titles) && titles.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var t in titles.EnumerateArray())
                {
                    if (t.TryGetProperty("title", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.String)
                        return tp.GetString();
                }
            }
            return string.Empty;
        }

        private static string ExtractProducerImageUrl(System.Text.Json.JsonElement entry)
        {
            if (entry.TryGetProperty("images", out var images) && images.ValueKind == System.Text.Json.JsonValueKind.Object &&
                images.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == System.Text.Json.JsonValueKind.Object &&
                jpg.TryGetProperty("image_url", out var url) && url.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return url.GetString();
            }
            return string.Empty;
        }
        private List<SearchChoiceItem> _allGenreChoices;

    /// <summary>The content mode the cached genre grid was built under.</summary>
    private ContentFilterMode? _genreChoicesMode;
        private List<SearchChoiceItem> _filteredGenreChoices = new();
        private string _genreTabFilterQuery = string.Empty;

        /// <summary>
        ///     Turns an enum member into the name MAL shows: SliceOfLife reads as "Slice of Life",
        ///     SciFi as "Sci-Fi". The raw enum name was what made the Genres tab look unfinished.
        /// </summary>
        public static string FormatGenreLabel(AnimeGenreSearch genre)
        {
            var raw = genre.ToString();
            var spaced = System.Text.RegularExpressions.Regex.Replace(raw, "(?<=[a-z])(?=[A-Z])", " ");
            switch (spaced)
            {
                case "Sci Fi":
                    return "Sci-Fi";
                case "Avante Garde":
                    return "Avant Garde";
                case "Shoujo Ai":
                case "Girls Love":
                    return "Girls Love";
                case "Shounen Ai":
                case "Boys Love":
                    return "Boys Love";
                default:
                    return spaced;
            }
        }

        public List<SearchChoiceItem> FilteredGenreChoices
        {
            get => _filteredGenreChoices;
            private set
            {
                _filteredGenreChoices = value ?? new List<SearchChoiceItem>();
                RaisePropertyChanged(() => FilteredGenreChoices);
            }
        }

        public string GenreFilterQuery
        {
            get => _genreTabFilterQuery;
            set
            {
                var next = value ?? string.Empty;
                if (string.Equals(_genreTabFilterQuery, next, StringComparison.Ordinal))
                    return;
                _genreTabFilterQuery = next;
                RaisePropertyChanged(() => GenreFilterQuery);
                EnsureGenresLoaded();
            }
        }

        public void EnsureGenresLoaded()
        {
            // Rebuilt when the content setting changes as well as on first use: a grid built under
            // Mature and shown again after a switch to Unfiltered would be missing categories, and one
            // built under Unfiltered would offer categories the new mode refuses.
            if (_allGenreChoices == null || _genreChoicesMode != Settings.ContentFilter)
            {
                _genreChoicesMode = Settings.ContentFilter;
                _allGenreChoices = Enum.GetValues(typeof(AnimeGenreSearch))
                    .Cast<AnimeGenreSearch>()
                    .Where(ContentFilter.AllowsGenre)
                    .Select(genre => new SearchChoiceItem(genre, FormatGenreLabel(genre)))
                    .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }

            var query = _genreTabFilterQuery?.Trim();
            FilteredGenreChoices = string.IsNullOrEmpty(query)
                ? new List<SearchChoiceItem>(_allGenreChoices)
                : _allGenreChoices
                    .Where(choice => choice.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    .ToList();
        }

        public int GenreListScrollPosition { get; set; }
        public int StudioListScrollPosition { get; set; }

        /// <summary>
        ///     Leaves a genre or studio browse and puts the page back on the user's own results.
        ///     <para>
        ///     It has to recompute the empty state here rather than leave it to the mode setter.
        ///     Setting AnimeSearch repopulates from the search lists, which is correct, but doing it
        ///     while the grid was still showing the catalogue left the two disagreeing: results on
        ///     screen with No results found drawn over them. Clearing the catalogue and announcing
        ///     the change together is what keeps them in step.
        ///     </para>
        /// </summary>
        public void ClearCatalogueSession()
        {
            CatalogueIsGenre = null;
            ActiveCatalogueTitle = null;
            CatalogueScrollPosition = 0;
            CatalogueScrollOffset = 0;
            CatalogueResults.Clear();
            // Through PopulateItems rather than by announcing CurrentSearchItems. That property is
            // computed, and re-raising it did not make the poster grid swap collections: the grid
            // went on showing the catalogue. Clearing and refilling the ObservableCollections does
            // refresh it, and it recomputes the empty state at the same moment, which is what keeps
            // the results and the No results found overlay from disagreeing.
            PopulateItems();
            RaisePropertyChanged(nameof(CurrentSearchItems));
        }

        private SearchPageNavigationArgs _catalogueArgs;
        private int _cataloguePage;
        private int _catalogueToken;
        public bool HasMoreCatalogue { get; private set; } = true;
        public bool IsLoadingMoreCatalogue { get; private set; }

        private AnimeGenreStudioQuery CreateCatalogueQuery(SearchPageNavigationArgs args, int page)
            => args.Studio.HasValue
                ? new AnimeGenreStudioQuery(args.Studio.Value, page)
                : new AnimeGenreStudioQuery(args.Genre.Value, page);

        public async Task LoadCatalogue(SearchPageNavigationArgs args)
        {
            var token = ++_catalogueToken;
            try
            {
                EmptyNoticeVisibility = false;
                IsFirstVisitGridVisible = false;
                GenreSelectionGridVisibility = false;
                Loading = true;
                IsLoadingMoreCatalogue = false;
                _catalogueArgs = args;
                CatalogueIsGenre = args.Studio.HasValue ? (bool?)false : (bool?)true;
                ActiveCatalogueTitle = args.CatalogueTitle;
                CatalogueScrollPosition = 0;
                CatalogueScrollOffset = 0;

                const int initialPages = 2;
                var allItems = new List<AnimeGeneralDetailsData>();
                bool hasMore = false;
                int pagesLoaded = 0;
                for (int page = 1; page <= initialPages; page++)
                {
                    var query = CreateCatalogueQuery(args, page);
                    var pageItems = await query.GetAnime();
                    hasMore = query.HasNextPage;
                    allItems.AddRange(pageItems);
                    pagesLoaded++;
                    if (!hasMore)
                        break;
                }
                if (token != _catalogueToken)
                    return;

                _cataloguePage = pagesLoaded;
                HasMoreCatalogue = hasMore;
                ResourceLocator.DispatcherAdapter.Run(() =>
                {
CatalogueResults.Clear();
            // Also drops the picker. It is raised when a catalogue is opened and nothing lowered it
            // again, so backing out of a browse left the genre or studio grid drawn over the
            // search results.
            GenreSelectionGridVisibility = false;
                    var seen = new HashSet<int>();
                    foreach (var item in allItems)
                        if (seen.Add(item.Id))
                            AnimeSearchItemViewModels.Add(new AnimeSearchItemViewModel(item, ViewModelLocator.AnimeList));
                    EmptyNoticeVisibility = AnimeSearchItemViewModels.Count == 0;
                    IsFirstVisitGridVisible = false;
                    // The grid binds CurrentSearchItems, which is this very collection for the
                    // anime mode, so the catalogue rows arrive through the collection's own change
                    // notifications and no swap of ItemsSource is needed.
                    RaisePropertyChanged(nameof(CurrentSearchItems));
                });
            }
            finally
            {
                if (token == _catalogueToken)
                    ResourceLocator.DispatcherAdapter.Run(() => Loading = false);
            }
        }

        public async Task LoadMoreCatalogue()
        {
            if (IsLoadingMoreCatalogue || !HasMoreCatalogue || _catalogueArgs == null || _cataloguePage == 0)
                return;
            IsLoadingMoreCatalogue = true;
            var token = _catalogueToken;
            try
            {
                var args = _catalogueArgs;
                var nextPage = _cataloguePage + 1;
                var query = CreateCatalogueQuery(args, nextPage);
                var items = await query.GetAnime();
                if (token != _catalogueToken)
                    return;
                _cataloguePage = nextPage;
                HasMoreCatalogue = query.HasNextPage;
                var newItems = items.Select(item => new AnimeSearchItemViewModel(item, ViewModelLocator.AnimeList)).ToList();
                ResourceLocator.DispatcherAdapter.Run(() =>
                {
                    var seen = new HashSet<int>(AnimeSearchItemViewModels.Select(result => result.Id));
                    foreach (var vm in newItems)
                        if (seen.Add(vm.Id))
                            AnimeSearchItemViewModels.Add(vm);
                });
            }
            catch (Exception)
            {
            }
            finally
            {
                if (token == _catalogueToken)
                    ResourceLocator.DispatcherAdapter.Run(() => IsLoadingMoreCatalogue = false);
            }
        }

        public void OnNavigatedFrom()
        {
            ViewModelLocator.GeneralMain.OnSearchQuerySubmitted -= SubmitQuery;
            _queryHandler = false;
        }

        public async void SubmitQuery(string query)
        {
            var generation = ++_queryGeneration;

            if (string.IsNullOrEmpty(query) || query == PrevQuery || query.Length < 2)
            {
                IsFirstVisitGridVisible = false;
                EmptyNoticeVisibility = false;
                return;
            }

            IsFirstVisitGridVisible = false;
            PrevQuery = query;
            Loading = true;
            try
            {
                EmptyNoticeVisibility = false;
                CurrentSearchItems.Clear();
_filters.Clear();
            // A new query starts unfiltered. Carrying the previous formats over would be
            // confusing rather than helpful, since the marks on the bar would be inherited
            // instead of chosen.
            _selectedTypes.Clear();
            RebuildTypeFilterChips();
            _allAnimeSearchItemViewModels = new List<AnimeSearchItemViewModel>();
                _allMangaSearchItemViewModels = new List<AnimeSearchItemViewModel>();

                var cleanQuery = Utilities.CleanAnimeTitle(query);
                var animeTask = Task.Run(async () => await new AnimeSearchQuery(cleanQuery).GetSearchResults());
                var mangaTask = Task.Run(async () => await new MangaSearchQuery(cleanQuery).GetSearchResults());

                var animeData = new List<AnimeGeneralDetailsData>();
                var mangaData = new List<AnimeGeneralDetailsData>();
                try { animeData = await animeTask; } catch (Exception) { }
                try { mangaData = await mangaTask; } catch (Exception) { }

                if (generation != _queryGeneration)
                    return;

                foreach (var item in animeData)
                {
                    _allAnimeSearchItemViewModels.Add(new AnimeSearchItemViewModel(item, ViewModelLocator.AnimeList));
                    if (!_filters.Contains(item.Type))
                        _filters.Add(item.Type);
                }
                foreach (var item in mangaData)
                {
                    _allMangaSearchItemViewModels.Add(new AnimeSearchItemViewModel(item, ViewModelLocator.AnimeList, false));
                    if (!_filters.Contains(item.Type))
                        _filters.Add(item.Type);
                }

                _lastLoadedQuery = query;

                ViewModelLocator.GeneralMain.PopulateSearchFilters(_filters);
                PopulateItems();
            }
            finally
            {
                // Title cleaning, the item ctors and PopulateSearchFilters were all
                // outside any guard, so a throw left the search scrim stuck.
                Loading = false;
            }
        }

        /// <summary>
        ///     The one collection the results grid binds to.
        ///     <para>
        ///     A genre or studio browse used to load into a collection of its own and this picked
        ///     between the two, but ItemsSource bound to a computed property does not re-read when
        ///     that property raises: the grid stayed on whichever collection it already had, so
        ///     backing out of a browse kept showing the browse. Both now feed the same collection,
        ///     so the grid is never asked to swap and ordinary collection notifications do the work.
        ///     </para>
        /// </summary>
        public ObservableCollection<AnimeSearchItemViewModel> CurrentSearchItems =>
            _animeSearch ? AnimeSearchItemViewModels : MangaSearchItemViewModels;

        /// <summary>
        ///     Rebuilds both result lists from the full result sets, applying the type filters.
        ///     <para>
        ///     Selecting several chips is a union rather than an intersection, so OVA plus TV shows
        ///     both. Nothing selected means everything, which is why the set being empty is the same
        ///     case as no filter at all.
        ///     </para>
        /// </summary>
        private bool MatchesTypeFilters(AnimeSearchItemViewModel item) =>
            _selectedTypes.Count == 0 ||
            (!string.IsNullOrWhiteSpace(item.Type) &&
             _selectedTypes.Contains(MalTypeParser.NormalizeKey(item.Type)));

        private void PopulateItems()
        {
            AnimeSearchItemViewModels.Clear();
            MangaSearchItemViewModels.Clear();
            foreach (var item in _allAnimeSearchItemViewModels.Where(MatchesTypeFilters))
                AnimeSearchItemViewModels.Add(item);
            foreach (var item in _allMangaSearchItemViewModels.Where(MatchesTypeFilters))
                MangaSearchItemViewModels.Add(item);
            EmptyNoticeVisibility = CurrentSearchItems.Count == 0;
        }

        private void ResetQuery()
        {
            PrevQuery = null;
        }

        /// <summary>
        ///     The fixed per-mode format lists behind the filter bar. These are MAL's own display
        ///     strings rather than invented labels, and they are complete on purpose: the previous
        ///     chips were whatever formats happened to appear in the current result set, capped at
        ///     five, which meant the row changed shape with every query and a format could only be
        ///     filtered by searching for something that had it.
        /// </summary>
        private static readonly string[] AnimeTypeFilters =
            { "TV", "ONA", "OVA", "Movie", "Special", "Music" };

        private static readonly string[] MangaTypeFilters =
            { "Manga", "Light Novel", "Novel", "One-shot", "Doujinshi", "Manhwa", "Manhua" };

        public ObservableCollection<SearchTypeFilterChip> TypeFilters { get; } = new();

        /// <summary>
        ///     Swaps the filter list when the Anime/Manga toggle changes, and drops anything
        ///     selected that does not exist in the new mode: carrying an OVA filter over to Manga
        ///     would silently filter every result away with no chip showing why.
        /// </summary>
        private void RebuildTypeFilterChips()
        {
            var labels = _animeSearch ? AnimeTypeFilters : MangaTypeFilters;
            var available = new HashSet<string>(labels.Select(MalTypeParser.NormalizeKey),
                StringComparer.Ordinal);
            _selectedTypes.RemoveWhere(key => !available.Contains(key));

            TypeFilters.Clear();
            TypeFilters.Add(new SearchTypeFilterChip("All") { Selected = _selectedTypes.Count == 0 });
            foreach (var label in labels)
                TypeFilters.Add(new SearchTypeFilterChip(label)
                {
                    Selected = _selectedTypes.Contains(MalTypeParser.NormalizeKey(label))
                });
        }

        public void ToggleTypeFilter(SearchTypeFilterChip chip)
        {
            if (chip == null)
                return;
            if (chip.Label == "All")
            {
                _selectedTypes.Clear();
            }
            else
            {
                var key = MalTypeParser.NormalizeKey(chip.Label);
                if (!_selectedTypes.Add(key))
                    _selectedTypes.Remove(key);
            }
            RebuildTypeFilterChips();
            PopulateItems();
        }

        /// <summary>
        ///     Backs the clear button in the search bar: text, results and filters all go, leaving
        ///     the page as it was before anything was typed.
        /// </summary>
        public void ClearSearch()
        {
            InternalQuery = "";
            _lastLoadedQuery = null;
            _allAnimeSearchItemViewModels = new List<AnimeSearchItemViewModel>();
            _allMangaSearchItemViewModels = new List<AnimeSearchItemViewModel>();
            _selectedTypes.Clear();
            _currrentFilter = null;
            RebuildTypeFilterChips();
            PopulateItems();
        }

        public void SubmitFilter(string filter)
        {
            _currrentFilter = filter == "None" ? "" : filter;
            PopulateItems();
        }

        #region Properties

        /// <summary>
        ///     Both backing lists start empty rather than null. The Anime/Manga toggle rebuilds the
        ///     filters and repopulates from these, and the toggle runs during Init, which is before
        ///     any search has replaced them: leaving this null threw an ArgumentNullException out of
        ///     Where and aborted the whole page initialisation.
        /// </summary>
        private List<AnimeSearchItemViewModel> _allAnimeSearchItemViewModels = new List<AnimeSearchItemViewModel>();
        private List<AnimeSearchItemViewModel> _allMangaSearchItemViewModels = new List<AnimeSearchItemViewModel>();

        public ObservableCollection<AnimeSearchItemViewModel> AnimeSearchItemViewModels { get; } =
            new ObservableCollection<AnimeSearchItemViewModel>();

        public ObservableCollection<AnimeSearchItemViewModel> MangaSearchItemViewModels { get; } =
            new ObservableCollection<AnimeSearchItemViewModel>();

        public ObservableCollection<MalFriend> UserResults { get; } =
            new ObservableCollection<MalFriend>();

        private string _userQuery = string.Empty;
        private int _userSearchGeneration;
        private bool _usersLoading;
        private bool _usersEmptyVisibility;

        public string UserQuery
        {
            get => _userQuery;
            set
            {
                var next = value ?? string.Empty;
                if (string.Equals(_userQuery, next, StringComparison.Ordinal))
                    return;
                _userQuery = next;
                RaisePropertyChanged(() => UserQuery);
            }
        }

        public bool UsersLoading
        {
            get => _usersLoading;
            private set
            {
                _usersLoading = value;
                RaisePropertyChanged(() => UsersLoading);
            }
        }

        public bool UsersEmptyVisible
        {
            get => _usersEmptyVisibility;
            private set
            {
                _usersEmptyVisibility = value;
                RaisePropertyChanged(() => UsersEmptyVisible);
            }
        }

        public async Task SearchUsersAsync(string query)
        {
            var trimmed = (query ?? string.Empty).Trim();
            if (trimmed.Length < 2)
            {
                UserResults.Clear();
                UsersEmptyVisible = false;
                return;
            }

            var gen = ++_userSearchGeneration;
            UserQuery = trimmed;
            UsersEmptyVisible = false;
            UsersLoading = true;
            try
            {
                var found = await Task.Run(() => new UserSearchQuery(trimmed).GetUsersAsync());
                if (gen != _userSearchGeneration)
                    return;

                UserResults.Clear();
                foreach (var user in found)
                    UserResults.Add(user);

                UsersEmptyVisible = UserResults.Count == 0;
            }
            catch
            {
                if (gen == _userSearchGeneration)
                    UsersEmptyVisible = UserResults.Count == 0;
            }
            finally
            {
                if (gen == _userSearchGeneration)
                    UsersLoading = false;
            }
        }

        public void ClearUserSearch()
        {
            ++_userSearchGeneration;
            UserQuery = string.Empty;
            UserResults.Clear();
            UsersEmptyVisible = false;
            UsersLoading = false;
        }

        /// <summary>
    ///     Kept only as an alias. The catalogue used to load into a collection of its own and
    ///     CurrentSearchItems picked between the two, but binding ItemsSource to a computed
    ///     property does not re-read when the property raises: the grid stayed on the collection it
    ///     had, so backing out of a genre browse kept showing the browse. One collection for both
    ///     means the grid is never asked to swap, and plain collection notifications do the work.
    /// </summary>
    public ObservableCollection<AnimeSearchItemViewModel> CatalogueResults => AnimeSearchItemViewModels;


        public AnimeSearchItemViewModel CurrentlySelectedItem
        {
            get => null;
//One way to VM
            set => value?.NavigateDetails();
        }

        private bool _loading;

        public bool Loading
        {
            get => _loading;
            set
            {
                _loading = value;
                RaisePropertyChanged(() => Loading);
            }
        }

        private bool _emptyNoticeVisibility;
        private bool _genreSelectionGridVisibility;
        private List<SearchChoiceItem> _availableSelectionChoices;
        private string _internalQuery;

public bool AnimeSearch
     {
     get => _animeSearch;
     set
     {
     _animeSearch = value;
     RaisePropertyChanged(() => AnimeSearch);
     RaisePropertyChanged(() => CurrentSearchItems);
     // Each mode has its own formats, so the filter bar has to be rebuilt with the toggle.
     // Anything marked that does not exist on the other side is dropped there, otherwise
     // switching from Anime to Manga with OVA selected would filter every row away with no
     // chip left showing why the grid is empty.
     RebuildTypeFilterChips();
     PopulateItems();
     }
     }

        public bool EmptyNoticeVisibility
        {
            get => _emptyNoticeVisibility;
            set
            {
                _emptyNoticeVisibility = value;
                RaisePropertyChanged(() => EmptyNoticeVisibility);
            }
        }

        public bool IsFirstVisitGridVisible
        {
            get => _isFirstVisitGridVisible;
            private set
            {
                _isFirstVisitGridVisible = value;
                RaisePropertyChanged(() => IsFirstVisitGridVisible);
            }
        }

        public bool DirectQueryInputVisibility
        {
            get => _directQueryInputVisibility;
            set
            {
                _directQueryInputVisibility = value;
                RaisePropertyChanged(() => DirectQueryInputVisibility);
            }
        }

        public bool GenreSelectionGridVisibility
        {
            get => _genreSelectionGridVisibility;
            set
            {
                _genreSelectionGridVisibility = value;
                RaisePropertyChanged(() => GenreSelectionGridVisibility);
            }
        }

        public List<SearchChoiceItem> AvailableSelectionChoices
        {
            get => _availableSelectionChoices;
            set
            {
                _availableSelectionChoices = value;
                RaisePropertyChanged(() => AvailableSelectionChoices);
            }
        }

        //used to update searchbox in desktop earch page in off pane --- one way
        public string InternalQuery
        {
            get => _internalQuery;
            set
            {
                _internalQuery = value;
                RaisePropertyChanged(() => InternalQuery);
            }
        }

        public ICommand SearchCommand => _searchCommand ?? (_searchCommand = new RelayCommand(Search));
        private ICommand _searchCommand;

        public ICommand ToggleSearchModeCommand => _toggleSearchModeCommand ?? (_toggleSearchModeCommand = new RelayCommand<string>(ToggleSearchMode));
        private ICommand _toggleSearchModeCommand;

        public ICommand SubmitFilterCommand => _submitFilterCommand ?? (_submitFilterCommand = new RelayCommand<string>(SubmitFilter));
        private ICommand _submitFilterCommand;

        public ICommand LoadMoreCatalogueCommand => _loadMoreCatalogueCommand ?? (_loadMoreCatalogueCommand = new RelayCommand(async () => await LoadMoreCatalogue()));
        private ICommand _loadMoreCatalogueCommand;


        private const int RecentSearchesMax = 5;
        public System.Collections.ObjectModel.ObservableCollection<string> RecentSearches { get; } =
            new System.Collections.ObjectModel.ObservableCollection<string>();

        public void PushRecentSearch(string query)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(query)) return;
                var q = query.Trim();
                RecentSearches.Remove(q); // dedupe
                RecentSearches.Insert(0, q);
                while (RecentSearches.Count > RecentSearchesMax)
                    RecentSearches.RemoveAt(RecentSearches.Count - 1);
                PersistRecentSearches();
            }
            catch { }
        }

        private async void PersistRecentSearches()
        {
            try
            {
                var data = new MALPlus.Models.Models.Misc.RoamingData<List<string>>
                {
                    Data = new List<string>(RecentSearches)
                };
                await ResourceLocator.DataCacheService.SaveDataRoaming(data, "MALPlus_RecentSearches_v1");
            }
            catch { }
        }

public async void LoadRecentSearches()
        {
            try
            {
                var data = await ResourceLocator.DataCacheService
                    .RetrieveDataRoaming<MALPlus.Models.Models.Misc.RoamingData<List<string>>>("MALPlus_RecentSearches_v1", -1);
                if (data?.Data != null)
                {
RecentSearches.Clear();
                        foreach (var q in data.Data) RecentSearches.Add(q);
                        while (RecentSearches.Count > RecentSearchesMax)
                            RecentSearches.RemoveAt(RecentSearches.Count - 1);
                    }
}
            catch { }
        }

        public void RemoveRecentSearch(string query)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(query))
                    return;

                var q = query.Trim();
                RecentSearches.Remove(q);
                PersistRecentSearches();
            }
            catch { }
        }

        private void Search()
        {
            if (!string.IsNullOrWhiteSpace(InternalQuery))
            {
                var navArgs = new SearchPageNavigationArgs
                {
                    Query = InternalQuery,
                    Anime = _animeSearch,
                    ForceQuery = true,
                    DisplayMode = SearchPageDisplayModes.Main
                };
                PushRecentSearch(InternalQuery);
                Init(navArgs);
            }
        }

        private void ToggleSearchMode(string mode)
        {
            if (mode == "true")
                AnimeSearch = true;
            else if (mode == "false")
                AnimeSearch = false;
            PopulateItems();
        }

        #endregion
    }
}

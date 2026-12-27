using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Search;
using MALPlus.XShared.Comm.Search;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{
    public class SearchEverywhereViewModel : ViewModelBase
    {
        /// <summary>
        ///     The All tab is an index, not a list to scroll through: five rows per section are
        ///     enough to send the reader to the Anime/Manga/Users tab for the rest.
        /// </summary>
        private const int MaxItemsPerSection = 5;

        private bool _queryHandler;
        private bool _loading;
        private bool _isEmptyNoticeVisible;
        private bool _isFirstVisitGridVisible = true;
        private string _prevQuery;

        public SmartObservableCollection<ISearchEverywhereItem> SearchResults { get; } =
            new SmartObservableCollection<ISearchEverywhereItem>();

        public bool Loading
        {
            get { return _loading; }
            private set
            {
                _loading = value;
                RaisePropertyChanged(() => Loading);
            }
        }

        public bool IsEmptyNoticeVisible
        {
            get { return _isEmptyNoticeVisible; }
            private set
            {
                _isEmptyNoticeVisible = value;
                RaisePropertyChanged(() => IsEmptyNoticeVisible);
            }
        }

        public bool IsFirstVisitGridVisible
        {
            get { return _isFirstVisitGridVisible; }
            private set
            {
                _isFirstVisitGridVisible = value;
                RaisePropertyChanged(() => IsFirstVisitGridVisible);
            }
        }

        public void Init(SearchPageNavArgsBase args)
        {
            if (!Loading && !SearchResults.Any())
            {
                IsFirstVisitGridVisible = true;
                IsEmptyNoticeVisible = false;
            }
            else
            {
                IsEmptyNoticeVisible = false;
                IsFirstVisitGridVisible = false;
            }

            if (args is SearchPageNavigationArgs a)
            {
                if (a.ForceQuery) _prevQuery = null;
                OnOnSearchQuerySubmitted(a.Query);
            }

            if (!_queryHandler)
                ViewModelLocator.GeneralMain.OnSearchDelayedQuerySubmitted += OnOnSearchQuerySubmitted;
            _queryHandler = true;

            if (!string.IsNullOrEmpty(ViewModelLocator.GeneralMain.CurrentSearchQuery))
            {
                var cur = ViewModelLocator.GeneralMain.CurrentSearchQuery;
                if (cur?.Equals(_prevQuery, StringComparison.CurrentCultureIgnoreCase) == true) _prevQuery = null;
                OnOnSearchQuerySubmitted(cur);
            }
        }

        private int _searchGeneration;

        private async void OnOnSearchQuerySubmitted(string query)
        {
            if ((query?.Equals(_prevQuery, StringComparison.CurrentCultureIgnoreCase) ?? true) ||
                string.IsNullOrEmpty(query))
                return;
            var gen = ++_searchGeneration;
            IsFirstVisitGridVisible = false;
            if (query.Length <= 2)
            {
                _prevQuery = null;
                SearchResults.Clear();
                IsEmptyNoticeVisible = false;
                IsFirstVisitGridVisible = true;
                Loading = false;
                return;
            }

            _prevQuery = query;

            SearchResults.Clear();
            Loading = true;

            var list = new List<ISearchEverywhereItem>();
            try
            {
                var remoteTask = new EverywhereSearchQuery().GetResult(query);
                var studiosTask = SearchLocalStudiosAsync(query);
                var musicTask = SearchMusicThemesAsync(query);
                await Task.WhenAll(remoteTask, studiosTask, musicTask);
                if (gen != _searchGeneration)
                    return;

                var searchResultsQuery = await remoteTask;
                var studioItems = await studiosTask;
                var musicItems = await musicTask;
                var categories = searchResultsQuery?.Categories ?? new List<Models.Models.ApiResponses.Category>();

                var sections = new List<(string Header, List<ISearchEverywhereItem> Items)>();
                var studiosAdded = false;

                foreach (var category in categories)
                {
                    if (!studiosAdded &&
                        string.Equals(category.Type, "user", StringComparison.OrdinalIgnoreCase) &&
                        studioItems.Count > 0)
                    {
                        sections.Add(("Studios", studioItems
                            .Take(MaxItemsPerSection)
                            .Cast<ISearchEverywhereItem>()
                            .ToList()));
                        studiosAdded = true;
                    }

                    var catItems = new List<ISearchEverywhereItem>();
                    foreach (var item in category.Items.OrderByDescending(item => item.EsScore))
                    {
                        if (catItems.Count >= MaxItemsPerSection)
                            break;

                        ISearchEverywhereItem listItem;
                        switch (category.Type)
                        {
                            case "anime":
                                listItem = new SearchEverywhereAnimeItem(item);
                                break;
                            case "manga":
                                listItem = new SearchEverywhereMangaItem(item);
                                break;
                            case "character":
                                listItem = new SearchEverywhereCharacterItem(item);
                                break;
                            case "person":
                                listItem = new SearchEverywherePersonItem(item);
                                break;
                            case "user":
                                listItem = new SearchEverywhereUserItem(item);
                                break;
                            default:
                                continue;
                        }

                        catItems.Add(listItem);
                    }

                    if (catItems.Count > 0)
                    {
                        var header = char.ToUpper(category.Type[0]) + category.Type.Substring(1);
                        sections.Add((header, catItems));
                    }
                }

                if (!studiosAdded && studioItems.Count > 0)
                    sections.Add(("Studios", studioItems
                        .Take(MaxItemsPerSection)
                        .Cast<ISearchEverywhereItem>()
                        .ToList()));

                if (musicItems.Count > 0)
                    sections.Add(("Music", musicItems
                        .Take(MaxItemsPerSection)
                        .Cast<ISearchEverywhereItem>()
                        .ToList()));

                // No separator rows: the section header already says where a group starts and
                // ends, and the rule only added noise between them.
                for (var si = 0; si < sections.Count; si++)
                {
                    list.Add(new SearchCategoryItem { Name = sections[si].Header });
                    list.AddRange(sections[si].Items);
                }

                SearchResults.AddRange(list);

                IsEmptyNoticeVisible = !SearchResults.Any();
            }
            catch (Exception)
            {
                IsEmptyNoticeVisible = true;
            }

            Loading = false;
        }

        private static Task<List<SearchEverywhereStudioItem>> SearchLocalStudiosAsync(string query)
        {
            return System.Threading.Tasks.Task.Run(async () =>
            {
                await StudioIconCache.EnsureLocalAssetsReadyAsync().ConfigureAwait(false);
                var matches = StudioCatalog.Search(query, maxResults: 8);
                var results = new List<SearchEverywhereStudioItem>(matches.Count);
                foreach (var entry in matches)
                {
                    var iconUrl = StudioIconCache.TryGetLocalOrMappedIconUrl(entry.MalId);
                    results.Add(new SearchEverywhereStudioItem(entry.Studio, entry.MalId, entry.Name, iconUrl));
                }
                return results;
            });
        }

        private static async Task<List<SearchEverywhereMusicItem>> SearchMusicThemesAsync(string query)
        {
            try
            {
                var items = await ThemeSearchQuery.SearchAsync(query, limit: MaxItemsPerSection).ConfigureAwait(false);
                return items
                    .Take(MaxItemsPerSection)
                    .Select(t => new SearchEverywhereMusicItem(t))
                    .ToList();
            }
            catch
            {
                return new List<SearchEverywhereMusicItem>();
            }
        }

        public void OnNavigatedFrom()
        {
            if (!ViewModelLocator.Mobile)
            {
                SearchResults?.Clear();
                _prevQuery = "";
            }

            ViewModelLocator.GeneralMain.OnSearchDelayedQuerySubmitted -= OnOnSearchQuerySubmitted;
            _queryHandler = false;
        }

        public void NavigateAnimeDetails(SearchEverywhereAnimeItem item)
        {
            ViewModelLocator.GeneralMain
                .Navigate(PageIndex.PageAnimeDetails,
                    new AnimeDetailsPageNavigationArgs(item.Item.Id, item.Item.Name, null, null,
                        new SearchPageNavigationArgs
                        {
                            Query = ViewModelLocator.SearchPage.PrevQuery,
                            Anime = false,
                            DisplayMode = ViewModelLocator.SearchPage.PrevArgs?.DisplayMode ?? SearchPageDisplayModes.Main,
                            Everywhere = true
                        })
                    {
                        Source = PageIndex.PageSearchEverywhere,
                        AnimeMode = true
                    });
        }

        public void NavigateMangaDetails(SearchEverywhereMangaItem item)
        {
            ViewModelLocator.GeneralMain
                .Navigate(PageIndex.PageAnimeDetails,
                    new AnimeDetailsPageNavigationArgs(item.Item.Id, item.Item.Name, null, null,
                        new SearchPageNavigationArgs
                        {
                            Query = ViewModelLocator.SearchPage.PrevQuery,
                            Anime = false,
                            DisplayMode = ViewModelLocator.SearchPage.PrevArgs?.DisplayMode ?? SearchPageDisplayModes.Main,
                            Everywhere = true
                        })
                    {
                        Source = PageIndex.PageSearchEverywhere,
                        AnimeMode = false
                    });
        }

        public void NavigateCharacterDetails(SearchEverywhereCharacterItem item)
        {
            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageSearchEverywhere,
                new SearchPageNavigationArgs {Everywhere = true, Query = _prevQuery });
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageCharacterDetails,
                new CharacterDetailsNavigationArgs {Id = item.Item.Id});
        }

        public void NavigateUserDetails(SearchEverywhereUserItem item)
        {
            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageSearchEverywhere,
                new SearchPageNavigationArgs { Everywhere = true, Query = _prevQuery});
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageProfile,
                new ProfilePageNavigationArgs
                {
                    AllowBackNavReset = false,
                    TargetUser = item.Item.Name
                });
        }

        public void NavigatePersonDetails(SearchEverywherePersonItem item)
        {
            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageSearchEverywhere,
                new SearchPageNavigationArgs {Everywhere = true, Query = _prevQuery });
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageStaffDetails,
                new StaffDetailsNaviagtionArgs {Id = item.Item.Id});
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Comm.Forums;
using MALPlus.XShared.Comm.MagicalRawQueries.Clubs;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels.Forums.Items;

namespace MALPlus.XShared.ViewModels.Clubs
{
    public class ClubActivityEntry
    {
        public string ClubName { get; set; }
        public string ClubImgUrl { get; set; }
        public string TopicTitle { get; set; }
        public string PostDate { get; set; }
        public string PostPreview { get; set; }
        public int TopicId { get; set; }
    }

    public class ClubIndexViewModel : ViewModelBase
    {
        private bool _loading;
        private SmartObservableCollection<MalClubEntry> _clubs;
        private string _searchQuery;
        private ObservableCollection<MalClubEntry> _myClubs;
        private List<MalClubEntry> _allClubs;
        private List<MalClubEntry> _lastQueryClubs;
        private bool _emptyNoticeVisibility;
        private int _currentPage = 1;
        private bool _moreButtonVisibility = true;
        private MalClubQueries.QueryType _queryType = MalClubQueries.QueryType.My;
        private ICommand _joinClubCommand;
        private bool _myClubsEmptyNoticeVisibility;

        public ClubIndexViewModel()
        {
        }

        public bool Loading
        {
            get { return _loading; }
            set
            {
                _loading = value;
                RaisePropertyChanged();
            }
        }

        private int _clubsTabIndex;

        /// <summary>
        ///     Lives here, not on the page: the tab containers bind against the
        ///     ViewModel, and a page-level property left every tab container visible
        ///     at once, stacking their empty views on top of each other.
        /// </summary>
        public int ClubsTabIndex
        {
            get { return _clubsTabIndex; }
            set
            {
                _clubsTabIndex = value;
                RaisePropertyChanged();
            }
        }

        public SmartObservableCollection<MalClubEntry> Clubs
        {
            get { return _clubs; }
            set
            {
                _clubs = value;
                RaisePropertyChanged();
            }
        }

        public ObservableCollection<MalClubEntry> MyClubs
        {
            get { return _myClubs; }
            set
            {
                if (_myClubs != null)
                    _myClubs.CollectionChanged -= OnMyClubsChanged;
                _myClubs = value;
                if (_myClubs != null)
                    _myClubs.CollectionChanged += OnMyClubsChanged;
                RaisePropertyChanged();
                RefreshFilteredMyClubs();
            }
        }

        private void OnMyClubsChanged(object sender, NotifyCollectionChangedEventArgs e)
            => RefreshFilteredMyClubs();

        private string _myFilterText = string.Empty;

        /// <summary>
        ///     Local name filter for the My Clubs tab, same bar as the Search tab:
        ///     filtering is client-side over the already-loaded joined clubs.
        /// </summary>
        public string MyFilterText
        {
            get { return _myFilterText; }
            set
            {
                _myFilterText = value;
                RaisePropertyChanged();
                RefreshFilteredMyClubs();
            }
        }

        public ObservableCollection<MalClubEntry> FilteredMyClubs { get; } =
            new ObservableCollection<MalClubEntry>();

        public string MyEmptyText => string.IsNullOrWhiteSpace(_myFilterText)
            ? "No clubs joined"
            : "No clubs match your filter";

        private void RefreshFilteredMyClubs()
        {
            var filter = (_myFilterText ?? string.Empty).Trim();
            var source = _myClubs ?? new ObservableCollection<MalClubEntry>();
            var filtered = string.IsNullOrEmpty(filter)
                ? source
                : source.Where(c => (c.Name ?? string.Empty)
                    .Contains(filter, StringComparison.OrdinalIgnoreCase));
            FilteredMyClubs.Clear();
            foreach (var entry in filtered)
                FilteredMyClubs.Add(entry);
            RaisePropertyChanged(nameof(MyEmptyText));
        }


        public string SearchQuery
        {
            get { return _searchQuery; }

            set
            {
                _searchQuery = value;
                RaisePropertyChanged();
            }
        }

        // Club searches keep their own recent-search history, separate from the
        // main Search page's MALPlus_RecentSearches_v1: the club catalogue is a
        // different corpus, so its suggestions must not share entries with it.
        private const int ClubRecentSearchesMax = 5;
        public ObservableCollection<string> ClubRecentSearches { get; } =
            new ObservableCollection<string>();

        public void PushClubRecentSearch(string query)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(query)) return;
                var q = query.Trim();
                ClubRecentSearches.Remove(q);
                ClubRecentSearches.Insert(0, q);
                while (ClubRecentSearches.Count > ClubRecentSearchesMax)
                    ClubRecentSearches.RemoveAt(ClubRecentSearches.Count - 1);
                PersistClubRecentSearches();
            }
            catch { }
        }

        private async void PersistClubRecentSearches()
        {
            try
            {
                var data = new MALPlus.Models.Models.Misc.RoamingData<List<string>>
                {
                    Data = new List<string>(ClubRecentSearches)
                };
                await ResourceLocator.DataCacheService.SaveDataRoaming(data, "MALPlus_ClubRecentSearches_v1");
            }
            catch { }
        }

        public async void LoadClubRecentSearches()
        {
            try
            {
                var data = await ResourceLocator.DataCacheService
                    .RetrieveDataRoaming<MALPlus.Models.Models.Misc.RoamingData<List<string>>>("MALPlus_ClubRecentSearches_v1", -1);
                if (data?.Data != null)
                {
                    ClubRecentSearches.Clear();
                    foreach (var q in data.Data) ClubRecentSearches.Add(q);
                    while (ClubRecentSearches.Count > ClubRecentSearchesMax)
                        ClubRecentSearches.RemoveAt(ClubRecentSearches.Count - 1);
                }
            }
            catch { }
        }

        public void RemoveClubRecentSearch(string query)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(query))
                    return;
                ClubRecentSearches.Remove(query.Trim());
                PersistClubRecentSearches();
            }
            catch { }
        }

        public bool EmptyNoticeVisibility
        {
            get { return _emptyNoticeVisibility; }
            set
            {
                _emptyNoticeVisibility = value;
                RaisePropertyChanged();
            }
        }

        public bool MoreButtonVisibility
        {
            get { return _moreButtonVisibility; }
            set
            {
                _moreButtonVisibility = value;
                RaisePropertyChanged();
            }
        }

        public bool MyClubsEmptyNoticeVisibility
        {
            get { return _myClubsEmptyNoticeVisibility; }
            set
            {
                _myClubsEmptyNoticeVisibility = value;
                RaisePropertyChanged();
            }
        }

        public MalClubQueries.QueryType QueryType
        {
            get { return _queryType; }
            set
            {
                _queryType = value;
                if (QueryType == MalClubQueries.QueryType.All)
                    LoadAllClubs();
                RaisePropertyChanged();
            }
        }



        public MalClubQueries.SearchCategory SearchCategory { get; set; }

        public async void NavigatedTo(bool force = false)
        {
            if (QueryType == MalClubQueries.QueryType.My)
            {
                if (_myClubs == null)
                {
                    Loading = true;
                    try
                    {
                        MyClubs = new ObservableCollection<MalClubEntry>(await MalClubQueries.GetClubs(QueryType, 0) ?? Enumerable.Empty<MalClubEntry>());
                        MyClubsEmptyNoticeVisibility = !MyClubs.Any();
                    }
                    catch (Exception)
                    {
                        EmptyNoticeVisibility = true;
                    }
                    finally
                    {
                        Loading = false;
                    }
                }
            }
        }

        private async void LoadAllClubs()
        {
            if (_allClubs == null)
            {
                Loading = true;
                try
                {
                    _allClubs = await MalClubQueries.GetClubs(MalClubQueries.QueryType.All, 0);
                    if (_allClubs != null && _allClubs.Any())
                    {
                        Clubs = new SmartObservableCollection<MalClubEntry>(_allClubs);
                        EmptyNoticeVisibility = false;
                    }
                    else
                    {
                        Clubs = new SmartObservableCollection<MalClubEntry>();
                        EmptyNoticeVisibility = true;
                    }
                }
                catch (Exception)
                {
                    Clubs = new SmartObservableCollection<MalClubEntry>();
                    EmptyNoticeVisibility = true;
                }
                finally
                {
                    Loading = false;
                }
            }
        }

        public ICommand SearchCommand => new RelayCommand( async () =>
        {
            _currentPage = 1;
            Loading = true;
            try
            {
                // Clubs is null until the first load completes, so this has to be
                // inside the guard: an NRE here escaped the async lambda and took
                // the whole process down.
                if (Clubs != null)
                    Clubs.Clear();
                EmptyNoticeVisibility = false;
                // Searching has to hit the public catalogue. With QueryType still
                // set to My the request went to clubs.php?action=myclubs, which
                // ignores the query, so every search came back empty.
                _queryType = MalClubQueries.QueryType.All;
                PushClubRecentSearch(SearchQuery);
                _lastQueryClubs = await MalClubQueries.GetClubs(MalClubQueries.QueryType.All, 0, SearchCategory, SearchQuery);
                if (_lastQueryClubs != null)
                {
                    Clubs = new SmartObservableCollection<MalClubEntry>(_lastQueryClubs);
                    MoreButtonVisibility = true;
                    EmptyNoticeVisibility = false;
                }
                else
                {
                    Clubs = new SmartObservableCollection<MalClubEntry>();
                    MoreButtonVisibility = false;
                    EmptyNoticeVisibility = true;
                }
            }
            catch (Exception)
            {
                Clubs = new SmartObservableCollection<MalClubEntry>();
                EmptyNoticeVisibility = true;
            }
            finally
            {
                Loading = false;
            }
        });

        public ICommand MoreCommand => new RelayCommand( async () =>
        {
            _currentPage++;
            Loading = true;
            try
            {
                var clubs = await MalClubQueries.GetClubs(QueryType, _currentPage, SearchCategory, SearchQuery);
                if (clubs != null)
                {
                    if(_lastQueryClubs != null)
                        _lastQueryClubs.AddRange(clubs);
                    else
                        _lastQueryClubs = new List<MalClubEntry>(clubs);

                    if(Clubs != null)
                        Clubs.AddRange(clubs);
                    else
                        Clubs = new SmartObservableCollection<MalClubEntry>(clubs);
                }
                else
                    MoreButtonVisibility = false;
            }
            catch (Exception)
            {
                MoreButtonVisibility = false;
            }
            finally
            {
                Loading = false;
            }
        });

        public ICommand NavigateDetailsCommand => new RelayCommand<MalClubEntry>(entry =>
        {
            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageClubIndex,null);
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageClubDetails,new ClubDetailsPageNavArgs{Id = entry.Id});
        });

        public ICommand JoinClubCommand => _joinClubCommand ?? (_joinClubCommand = new RelayCommand<MalClubEntry>( async entry =>
        {
            switch (entry.JoinType)
            {
                case MalClubEntry.JoinAction.Join:
                    await MalClubQueries.JoinClub(entry.Id);
                    MyClubs.Add(entry);
                    break;
                case MalClubEntry.JoinAction.Request:
                    await MalClubQueries.RequestJoinClub(entry.Id);
                    break;
                case MalClubEntry.JoinAction.AcceptDeny:
                    await MalClubQueries.AcceptDenyInvitation(entry.Id, true);
                    MyClubs.Add(entry);
                    break;
            }

            entry.JoinType = MalClubEntry.JoinAction.None;
        }));

        private bool _clubActivityLoaded;
        private ICommand _loadClubActivityCommand;
        // Entering the tab loads once; the command used to refetch the joined
        // clubs plus five topic lists on every entry, flashing the full-page
        // Loading overlay and discarding the list the user was reading.
        // Pull-to-refresh goes through ReloadClubActivity instead.
        public ICommand LoadClubActivityCommand => _loadClubActivityCommand ?? (_loadClubActivityCommand = new RelayCommand(async () =>
        {
            await LoadClubActivityAsync(false);
        }));

        public void ReloadClubActivity() => _ = LoadClubActivityAsync(true);

        private async Task LoadClubActivityAsync(bool force)
        {
            if (_clubActivityLoaded && !force)
                return;
            Loading = true;
            try
            {
                var clubs = await MalClubQueries.GetClubs(MalClubQueries.QueryType.My, 0);
                var activity = new List<ClubActivityEntry>();
                if (clubs != null)
                {
                    // First 5 clubs, 3 topics each, fetched in parallel: the
                    // sequential version paid five round trips one after another.
                    var perClub = await Task.WhenAll(clubs.Take(5).Select(async club =>
                    {
                        var entries = new List<ClubActivityEntry>();
                        try
                        {
                            var topics = await new ForumBoardTopicsQuery(club.Id, 1).GetTopicPosts(null, false);
                            if (topics?.ForumTopicEntries != null)
                            {
                                foreach (var topic in topics.ForumTopicEntries.Take(3))
                                {
                                    entries.Add(new ClubActivityEntry
                                    {
                                        ClubName = club.Name,
                                        ClubImgUrl = club.ImgUrl,
                                        TopicTitle = topic.Title,
                                        PostDate = topic.LastPostDate,
                                        PostPreview = topic.Op,
                                        TopicId = int.Parse(topic.Id)
                                    });
                                }
                            }
                        }
                        catch { }
                        return entries;
                    }));
                    foreach (var entries in perClub)
                        activity.AddRange(entries);
                }
                ClubActivity = activity;
                _clubActivityLoaded = true;
            }
            finally
            {
                Loading = false;
            }
        }

        // Stable instance: returning a fresh list from the getter handed the
        // CollectionView a different source on every read and its EmptyView never
        // appeared.
        private List<ClubActivityEntry> _clubActivity = new List<ClubActivityEntry>();
        public List<ClubActivityEntry> ClubActivity
        {
            get => _clubActivity ?? new List<ClubActivityEntry>();
            set
            {
                _clubActivity = value;
                RaisePropertyChanged();
            }
        }

        public async void ReloadMyClubs()
        {
            Loading = true;
            try
            {
                // GetClubs answers null when the request or the parse fails, and
                // feeding that to the collection constructor threw: Loading stayed
                // true forever and the whole page rendered empty.
                var clubs = await MalClubQueries.GetClubs(MalClubQueries.QueryType.My, 0);
                MyClubs = new ObservableCollection<MalClubEntry>(clubs ?? Enumerable.Empty<MalClubEntry>());
                MyClubsEmptyNoticeVisibility = !MyClubs.Any();
            }
            catch (Exception)
            {
                MyClubs = new ObservableCollection<MalClubEntry>();
                MyClubsEmptyNoticeVisibility = true;
            }
            finally
            {
                Loading = false;
            }
        }
    }
}

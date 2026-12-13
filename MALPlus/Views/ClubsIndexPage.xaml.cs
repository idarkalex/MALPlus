using MALPlus.Controls;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Clubs;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class ClubsIndexPage : ContentPage, ITabSwipeHost
{
    private bool _initialized;
    private bool _preserveTabOnReturn;
    private int _myClubsScrollIndex = -1;
    private int _clubSearchScrollIndex = -1;
    private int _clubActivityScrollIndex = -1;
    private ClubIndexViewModel Vm => (ClubIndexViewModel)BindingContext;

    public ClubsIndexPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.ClubIndex;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_preserveTabOnReturn)
        {
            // Back from a club/topic opened off a tab: the view model kept the
            // tab, the query and the results, but the unconditional reset below
            // sent every return to My Clubs. Restore where the user left off.
            _preserveTabOnReturn = false;
            var tab = Vm.ClubsTabIndex;
            if (TabStrip.Children.Count > 0)
                HighlightTab(tab);
            MainThread.BeginInvokeOnMainThread(() => RestoreClubsScroll(tab));
            return;
        }
        // The page instance is reused, so a previous visit could leave the view
        // model pointing at another tab and none of the containers visible.
        Vm.ClubsTabIndex = 0;
        if (TabStrip.Children.Count > 0)
            HighlightTab(0);
        if (_initialized) return;
        _initialized = true;
        BuildTabs();
        Vm.LoadClubRecentSearches();
        try
        {
            Vm.ReloadMyClubs();
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(200);
                if (!Vm.Loading) break;
            }
            HighlightTab(0);
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubsIndex", "MALPLUS ClubsIndexPage Init failed: " + ex.Message);
        }
    }

    private void BuildTabs()
    {
        TabStrip.Children.Clear();
        var tabs = new[] { ("My Clubs", 0), ("Search", 1), ("Activity", 2) };
        for (int i = 0; i < tabs.Length; i++)
        {
            var (label, index) = tabs[i];
            int captured = index;
            var button = TabChipHelper.CreateChip(label, captured, (s, e) => OnTabClicked(captured), index == Vm.ClubsTabIndex);
            TabStrip.Children.Add(button);
        }
    }

    private void HighlightTab(int activeIndex)
    {
        for (int i = 0; i < TabStrip.Children.Count; i++)
        {
            if (TabStrip.Children[i] is Button b)
            {
                var isActive = i == activeIndex;
                TabChipHelper.ApplyStyle(b, isActive);
                if (isActive)
                {
                    ScrollTabIntoView(activeIndex);
                }
            }
        }
    }

    private int _tabStripGeneration;

    private static async Task SafeScrollToAsync(ScrollView scroll, double x, double y, bool animated)
    {
        if (scroll == null)
            return;
        try
        {
            if (!MainThread.IsMainThread)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    try { await scroll.ScrollToAsync(x, y, animated); } catch { }
                });
            }
            else
            {
                await scroll.ScrollToAsync(x, y, animated);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubsIndex", $"[SafeScrollToAsync] Scroll failed: {ex.Message}");
        }
    }

    // Measured target like SearchPage/AnimeDetailsPage: ScrollToAsync(element)
    // measured against a moving strip snapped it back during fast scrolls.
    private void ScrollTabIntoView(int idx)
    {
        try
        {
            if (TabStripScroll == null || idx < 0)
                return;

            var buttons = TabStrip.Children.OfType<Button>().ToList();
            if (idx >= buttons.Count)
                return;

            var generation = ++_tabStripGeneration;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (generation != _tabStripGeneration)
                    return;
                var viewport = TabStripScroll.Width;
                if (viewport <= 0)
                    return;

                var stack = TabStripScroll.Content as Layout;
                if (stack == null)
                    return;

                var paddingLeft = TabStripScroll.Padding.Left;
                var paddingRight = TabStripScroll.Padding.Right;
                var contentWidth = stack.Width + paddingLeft + paddingRight;
                if (contentWidth <= viewport)
                    return;

                var maxScroll = Math.Max(0, contentWidth - viewport);

                var firstVisibleIndex = -1;
                var lastVisibleIndex = -1;
                for (var i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i] != null && buttons[i].IsVisible)
                    {
                        if (firstVisibleIndex == -1) firstVisibleIndex = i;
                        lastVisibleIndex = i;
                    }
                }

                double targetX;
                if (idx == firstVisibleIndex || idx == 0)
                {
                    targetX = 0;
                }
                else if (idx == lastVisibleIndex || idx >= buttons.Count - 1)
                {
                    targetX = maxScroll;
                }
                else
                {
                    var btn = buttons[idx];
                    if (btn == null || btn.Width <= 0)
                        return;
                    var btnCenter = paddingLeft + btn.X + (btn.Width / 2.0);
                    targetX = Math.Clamp(btnCenter - (viewport / 2.0), 0, maxScroll);
                }

                _ = SafeScrollToAsync(TabStripScroll, targetX, 0, true);
            });
        }
        catch { }
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (Vm == null) return false;
        var current = Vm.ClubsTabIndex;
        var next = current + (direction > 0 ? 1 : -1);
        if (next < 0 || next > 2)
            return false;

        OnTabClicked(next);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CloseClubRecents();
    }

    private void CloseClubRecents()
    {
        if (ClubRecentDrop != null)
            ClubRecentDrop.IsVisible = false;
    }

    private void OnClubSearchFocused(object sender, FocusEventArgs e)
    {
        if (Vm?.ClubRecentSearches != null && Vm.ClubRecentSearches.Count > 0 && ClubRecentDrop != null)
            ClubRecentDrop.IsVisible = true;
    }

    private void OnClubsResultsScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        _clubSearchScrollIndex = e.LastVisibleItemIndex;
        CloseClubRecents();
    }

    private void OnMyClubsScrolled(object sender, ItemsViewScrolledEventArgs e)
        => _myClubsScrollIndex = e.LastVisibleItemIndex;

    private void OnActivityScrolled(object sender, ItemsViewScrolledEventArgs e)
        => _clubActivityScrollIndex = e.LastVisibleItemIndex;

    private void RestoreClubsScroll(int tab)
    {
        try
        {
            switch (tab)
            {
                case 0:
                    if (_myClubsScrollIndex >= 0)
                        MyClubsList?.ScrollTo(_myClubsScrollIndex, false);
                    break;
                case 1:
                    if (_clubSearchScrollIndex >= 0)
                        ClubsSearchResults?.ScrollTo(_clubSearchScrollIndex, false);
                    break;
                case 2:
                    if (_clubActivityScrollIndex >= 0)
                        ActivityList?.ScrollTo(_clubActivityScrollIndex, false);
                    break;
            }
        }
        catch { }
    }

    private void OnClubRecentRowTapped(object sender, TappedEventArgs e)
    {
        if (e?.Parameter is not string q || string.IsNullOrWhiteSpace(q))
            return;
        if (Vm != null)
            Vm.SearchQuery = q;
        if (SearchEntry != null)
            SearchEntry.Text = q;
        CloseClubRecents();
        ExecuteSearch();
    }

    private void OnClubRecentRemoveTapped(object sender, TappedEventArgs e)
    {
        if (e?.Parameter is string q)
            Vm?.RemoveClubRecentSearch(q);
        if (Vm?.ClubRecentSearches == null || Vm.ClubRecentSearches.Count == 0)
            CloseClubRecents();
    }

    private void OnTabClicked(int index)
    {
        if (index != 1)
            CloseClubRecents();
        Vm.ClubsTabIndex = index;
        HighlightTab(index);
        // The activity list was never requested on tab switch, so the tab stayed
        // blank instead of loading the club posts.
        if (index == 2)
            Vm.LoadClubActivityCommand?.Execute(null);
    }

    private void OnRefreshMy(object sender, EventArgs e)
    {
        try { Vm.ReloadMyClubs(); } catch { }
    }

    private void OnSearchRefresh(object sender, EventArgs e)
    {
        ExecuteSearch();
    }

    private void OnActivityRefresh(object sender, EventArgs e)
    {
        // Pull-to-refresh is the explicit reload; tab entry uses the cached list.
        try { Vm.ReloadClubActivity(); } catch { }
    }

    private void OnSearchButtonTapped(object sender, EventArgs e)
    {
        ExecuteSearch();
    }

    private void OnClearSearchClicked(object sender, EventArgs e)
    {
        if (Vm != null)
            Vm.SearchQuery = string.Empty;
        if (SearchEntry != null)
        {
            SearchEntry.Text = string.Empty;
            SearchEntry.Focus();
        }
    }

    private void OnClearMyFilterClicked(object sender, EventArgs e)
    {
        if (Vm != null)
            Vm.MyFilterText = string.Empty;
        if (MySearchEntry != null)
        {
            MySearchEntry.Text = string.Empty;
            MySearchEntry.Focus();
        }
    }

    private void OnSearchCompleted(object sender, EventArgs e)
    {
        ExecuteSearch();
    }

    private void ExecuteSearch()
    {
        CloseClubRecents();
        try
        {
            if (SearchEntry != null)
            {
                SearchEntry.Unfocus();
                if (Vm != null && !string.IsNullOrWhiteSpace(SearchEntry.Text))
                {
                    Vm.SearchQuery = SearchEntry.Text.Trim();
                }
            }
            Vm?.SearchCommand?.Execute(null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubsIndex", "MALPLUS club search failed: " + ex.Message);
        }
    }

    private async void OnClubTapped(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is MalClubEntry entry)
            {
                ((CollectionView)sender).SelectedItem = null;
                _preserveTabOnReturn = true;
                await Shell.Current.GoToAsync($"clubdetails?id={entry.Id}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubsIndex", "MALPLUS club nav failed: " + ex.Message);
        }
    }

    private async void OnActivityTapped(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is ClubActivityEntry entry)
            {
                ((CollectionView)sender).SelectedItem = null;
                _preserveTabOnReturn = true;
                await Shell.Current.GoToAsync($"forumtopic?id={entry.TopicId}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubsIndex", "MALPLUS activity nav failed: " + ex.Message);
        }
    }
}

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    private void OnTabButtonClicked(object sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string parameter && int.TryParse(parameter, out var tabIndex))
        {
            var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
            _ = SelectTabAsync(tabIndex, direction);
        }
    }

#if DEBUG
    internal Task SelectTabForSmokeAsync(int tabIndex)
    {
        var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
        return SelectTabAsync(tabIndex, direction);
    }

    internal bool IsTabVisibleForSmoke(int tabIndex) => IsTabVisible(tabIndex);

    internal Task ScrollHeroForSmokeAsync(double y) =>
        PageScroll != null ? SafeScrollToAsync(PageScroll, 0, y, false) : Task.CompletedTask;

    internal double GetPageScrollYForSmoke() => PageScroll?.ScrollY ?? 0;
#endif

    private void OnTabTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not string parameter || !int.TryParse(parameter, out var tabIndex))
            return;
        var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
        _ = SelectTabAsync(tabIndex, direction);
    }

    private bool IsTabWarm(int tabIndex)
    {
        if (Vm == null) return false;
        switch (tabIndex)
        {
            // The OP/ED tab rides on the details payload, so it is warm exactly when Overview is.
            case 2: return Vm.DetailsLoaded || Vm.DetailsRowsLoaded;
            case 1: return Vm.EpisodesLoaded;
            case 3: return Vm.ReviewsLoaded;
            case 4: return Vm.RecommendationsLoaded;
            case 5: return Vm.RelatedLoaded;
            case 6:
            case 7: return Vm.CharactersLoaded;
            default: return true;
        }
    }

    /// <summary>
    ///     Memory breadcrumb. The details page used to sit at ~900MB RSS on a long-runner and we
    ///     need to tell apart the three things that can dominate it: decoded artwork (Android
    ///     graphics), the managed heap (which lives in NATIVE memory under Mono/AOT, so it shows
    ///     up as Native Heap and not as a managed counter) and one Java peer object per view.
    /// </summary>
    public static void LogMemory(string label)
    {
        try
        {
            long managed = GC.GetTotalMemory(false);
            long committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
            global::Android.Util.Log.Info("MALPlusMem",
                $"{label} gcHeap={managed / 1048576}MB committed={committed / 1048576}MB");
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Warn("MALPlusMem", "LogMemory failed: " + e.GetType().Name);
        }
    }

    /// <summary>
    ///     Remembers the tab the user picked by hand. Only the START of the background warm-up
    ///     chain moves: the sequence itself is always General, Details, Episodes, Reviews,
    ///     Recommendations, Related, Characters, Staff.
    /// </summary>
    private void RememberPreferredTab(int tabIndex)
    {
        try { Settings.DetailsLastTab = tabIndex; }
        catch { }
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (Vm == null || _swipeTabBusy)
            return false;
        if (DetailsSheet?.IsOpen == true || (VideoOverlay?.IsVisible ?? false))
            return false;
        var next = FindAdjacentVisibleTab(Vm.DetailsPivotSelectedIndex, direction);
        if (next == null)
            return false;
        _swipeTabBusy = true;
        _ = SelectSwipeTabAsync(next.Value, direction);
        return true;
    }

    private async Task SelectSwipeTabAsync(int tabIndex, int direction)
    {
        try
        {
            await SelectTabAsync(tabIndex, direction);
        }
        finally
        {
            _swipeTabBusy = false;
        }
    }

    private void SnapSwipePreviewImmediate()
    {
        if (!_swipePreviewAnimating && !_swipeTabBusy && _swipePreviewIndex < 0)
            return;

        var nextIndex = _swipePreviewIndex;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = nextIndex >= 0 ? PanelForTab(nextIndex) : null;

        if (currentPanel != null)
        {
            currentPanel.CancelAnimations();
            currentPanel.TranslationX = 0;
        }
        if (nextPanel != null)
        {
            nextPanel.CancelAnimations();
            nextPanel.TranslationX = 0;
        }

        if (TabContentHost != null)
        {
            TabContentHost.CancelAnimations();
            TabContentHost.IsClippedToBounds = _swipePreviewClipped;
            TabContentHost.HeightRequest = -1;
            TabContentHost.TranslationX = 0;
        }

        if (_swipeTabBusy && nextIndex >= 0 && Vm != null)
        {
            Vm.DetailsPivotSelectedIndex = nextIndex;
            _lastTabIndex = nextIndex;
            RememberPreferredTab(nextIndex);
            MaintainScrollOnTabSwitch();
        }

        ApplyTabActiveState();

        _swipePreviewIndex = -1;
        _swipePreviewAnimating = false;
        _swipePreviewDx = 0;
        _swipeTabBusy = false;
    }

    bool ISwipePreviewHost.BeginSwipePreview(int direction)
    {
        if (Vm == null)
            return false;
        if (DetailsSheet?.IsOpen == true || (VideoOverlay?.IsVisible ?? false))
            return false;

        // If a previous swipe animation is still settling, snap it immediately so fast consecutive swipes work!
        if (_swipePreviewAnimating || _swipeTabBusy)
            SnapSwipePreviewImmediate();

        if (direction == 0 || TabContentHost == null || TabContentHost.Width <= 0 || TabContentHost.Height <= 0)
            return false;
        if (Math.Abs(TabContentHost.TranslationX) > 0.5)
            return false;

        var currentIndex = Vm.DetailsPivotSelectedIndex;
        var next = FindAdjacentVisibleTab(currentIndex, direction);
        if (next == null)
            return false;

        var currentPanel = PanelForTab(currentIndex);
        var nextPanel = PanelForTab(next.Value);
        if (currentPanel == null || nextPanel == null)
            return false;

        var width = TabContentHost.Width;
        _swipePreviewIndex = next.Value;
        _swipePreviewDirection = direction;
        _swipePreviewDx = 0;
        _swipePreviewClipped = TabContentHost.IsClippedToBounds;
        TabContentHost.HeightRequest = TabContentHost.Height;
        TabContentHost.IsClippedToBounds = true;

        currentPanel.TranslationX = 0;
        nextPanel.TranslationX = direction > 0 ? width : -width;
        nextPanel.IsVisible = true;

        LoadTabData(next.Value);
        return true;
    }

    void ISwipePreviewHost.UpdateSwipePreview(double dxDips)
    {
        if (_swipePreviewIndex < 0 || Vm == null || TabContentHost == null)
            return;

        var width = TabContentHost.Width;
        if (width <= 0)
            return;

        var currentPanel = PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(_swipePreviewIndex);
        if (currentPanel == null || nextPanel == null)
            return;

        var travel = _swipePreviewDirection > 0 ? Math.Min(0, dxDips) : Math.Max(0, dxDips);
        travel = Math.Max(-width, Math.Min(width, travel));
        _swipePreviewDx = travel;
        currentPanel.TranslationX = travel;
        nextPanel.TranslationX = travel + (_swipePreviewDirection > 0 ? width : -width);
    }

    void ISwipePreviewHost.EndSwipePreview(double dxDips, double velocityDipsPerSecond)
    {
        if (_swipePreviewIndex < 0)
            return;

        var distance = Math.Abs(_swipePreviewDx);
        var width = TabContentHost?.Width ?? 0;
        if (width <= 0)
        {
            CompleteSwipePreview();
            return;
        }

        var commit = distance >= Math.Max(36, width * 0.16)
                     || (Math.Abs(velocityDipsPerSecond) >= 450 && distance >= 18);
        if (commit)
            _swipeTabBusy = true;
        _ = FinishSwipePreviewAsync(commit);
    }

    private async Task FinishSwipePreviewAsync(bool commit)
    {
        _swipePreviewAnimating = true;
        var nextIndex = _swipePreviewIndex;
        var direction = _swipePreviewDirection;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(nextIndex);

        try
        {
            if (currentPanel == null || nextPanel == null || TabContentHost == null)
                return;

            var width = TabContentHost.Width;
            var currentTarget = commit ? (direction > 0 ? -width : width) : 0;
            var nextTarget = commit ? 0 : (direction > 0 ? width : -width);

            await Task.WhenAll(
                currentPanel.TranslateToAsync(currentTarget, 0, SwipeSettleLength, Easing.CubicOut),
                nextPanel.TranslateToAsync(nextTarget, 0, SwipeSettleLength, Easing.CubicOut));

            if (commit && Vm != null)
            {
                Vm.DetailsPivotSelectedIndex = nextIndex;
                _lastTabIndex = nextIndex;
                RememberPreferredTab(nextIndex);
                MaintainScrollOnTabSwitch();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS swipe preview failed: " + ex.Message);
        }
        finally
        {
            if (currentPanel != null)
                currentPanel.TranslationX = 0;
            if (nextPanel != null)
                nextPanel.TranslationX = 0;

            if (TabContentHost != null)
            {
                TabContentHost.IsClippedToBounds = _swipePreviewClipped;
                TabContentHost.HeightRequest = -1;
            }

            ApplyTabActiveState();

            _swipePreviewIndex = -1;
            _swipePreviewAnimating = false;
            _swipePreviewDx = 0;
            _swipeTabBusy = false;

            if (commit && nextIndex >= 1)
                _ = TopUpTabUntilScrollable(nextIndex);
        }
    }

    private void CompleteSwipePreview()
    {
        var nextIndex = _swipePreviewIndex;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(nextIndex);
        if (currentPanel != null)
            currentPanel.TranslationX = 0;
        if (nextPanel != null)
            nextPanel.TranslationX = 0;

        if (TabContentHost != null)
        {
            TabContentHost.IsClippedToBounds = _swipePreviewClipped;
            TabContentHost.HeightRequest = -1;
        }

        ApplyTabActiveState();

        _swipePreviewIndex = -1;
        _swipePreviewAnimating = false;
        _swipeTabBusy = false;
    }

    private readonly View[] _lazyTabPanels = new View[8];

    private View EnsureTabPanel(int index)
    {
        if (index == 0)
            return OverviewPanel;
        if (index < 1 || index > 7)
            return null;
        if (_lazyTabPanels[index] != null)
            return _lazyTabPanels[index];

        var key = $"Tab{index}Template";
        if (Resources.TryGetValue(key, out var raw) && raw is DataTemplate template &&
            template.CreateContent() is View panel)
        {
            panel.BindingContext = BindingContext;
            panel.IsVisible = false;
            _lazyTabPanels[index] = panel;
            TabContentHost?.Children.Add(panel);
            if (index == 1)
                BindLazyEpisodeControls(panel);
            return panel;
        }
        return null;
    }

    private void ApplyPanelVisibility(int selected)
    {
        if (selected >= 1 && selected <= 7)
            EnsureTabPanel(selected);
        if (OverviewPanel != null)
            OverviewPanel.IsVisible = selected == 0;
        for (var i = 1; i <= 7; i++)
        {
            if (_lazyTabPanels[i] != null)
                _lazyTabPanels[i].IsVisible = selected == i;
        }
    }

    private View PanelForTab(int index) => EnsureTabPanel(index);

    private void ResetTabScrollToTop(bool animated = true)
    {
        _lastProgressiveAppendScrollY = double.NaN;
        _lastProgressiveAppendTimestamp = 0;

        if (PageScroll != null && PageScroll.ScrollY > 0)
        {
            _ = SafeScrollToAsync(PageScroll, 0, 0, animated);
        }
    }

    private async Task SelectTabAsync(int tabIndex, int direction)
    {
        if (Vm == null || tabIndex < 0 || tabIndex > 7 || !IsTabVisible(tabIndex))
            return;
        var changed = Vm.DetailsPivotSelectedIndex != tabIndex;
        if (changed)
        {
            Vm.DetailsPivotSelectedIndex = tabIndex;
            _lastTabIndex = tabIndex;
            RememberPreferredTab(tabIndex);
            MaintainScrollOnTabSwitch();
        }
        ApplyTabActiveState();
#if ANDROID
        PrewarmActiveTabThumbnails(tabIndex);
#endif
        if (tabIndex == 6 || tabIndex == 7)
            Vm?.RefreshShowAllButtons();
        if (changed)
            await AnimateTabTransitionAsync(direction);
#if ANDROID
        if (changed)
            TrimInactiveHeavyTabs(tabIndex);
#endif
        if (tabIndex >= 1)
            await TopUpTabUntilScrollable(tabIndex);
    }

#if ANDROID
    private void PrewarmActiveTabThumbnails(int activeTab)
    {
        try
        {
            if (Vm == null)
                return;

            if (activeTab == 5 && Vm.RelatedAnime != null)
            {
                int limit = Math.Min(24, Vm.RelatedAnime.Count);
                for (int i = 0; i < limit; i++)
                {
                    var url = Vm.RelatedAnime[i]?.ImgUrl;
                    if (!string.IsNullOrWhiteSpace(url))
                        MALPlus.Services.AndroidPosterThumbnailCache.Prewarm(url);
                }
            }
            else if (activeTab == 4 && Vm.Recommendations != null)
            {
                int limit = Math.Min(16, Vm.Recommendations.Count);
                for (int i = 0; i < limit; i++)
                {
                    var url = Vm.Recommendations[i]?.ImageUrl;
                    if (!string.IsNullOrWhiteSpace(url))
                        MALPlus.Services.AndroidPosterThumbnailCache.Prewarm(url);
                }
            }
        }
        catch { }
    }

    private void TrimInactiveHeavyTabs(int activeTab)
    {
        if (activeTab != 4 && DisplayedRecommendations.Count > 0)
            DisplayedRecommendations.Clear();

        if (activeTab != 5 && DisplayedRelated.Count > 0)
        {
            DisplayedRelated.Clear();
            _relatedShown = 0;
            NotifyStateProperties();
        }

        if (activeTab != 6 && (DisplayedCharacters.Count > 0 || DisplayedMangaCharacters.Count > 0))
        {
            DisplayedCharacters.Clear();
            DisplayedMangaCharacters.Clear();
            _charactersShown = 0;
            _mangaCharactersShown = 0;
            OnPropertyChanged(nameof(CharactersListHeight));
            OnPropertyChanged(nameof(MangaCharactersListHeight));
        }

        if (activeTab != 7 && DisplayedStaff.Count > 0)
        {
            DisplayedStaff.Clear();
            _staffShown = 0;
            OnPropertyChanged(nameof(StaffListHeight));
        }
    }
#endif

    /// <summary>
    ///     A list tab opens with one chunk, and on a tall screen that chunk is shorter than the
    ///     viewport. A ScrollView with nothing to scroll raises no Scrolled event, so the scroll
    ///     driven growth in OnPageScrolled never fires and the rest of the list is unreachable.
    ///     This tops the list up in chunks, with a beat between them so each chunk paints on its
    ///     own, until it is tall enough to scroll; from there normal scrolling takes over and
    ///     keeps appending. Applies to every growing tab, not just the poster grids: they all
    ///     hang off the same page scroll and all of them used to stall at the first chunk.
    /// </summary>
    private async Task TopUpTabUntilScrollable(int tabIndex)
    {
        // The list tabs below keep loading as the user scrolls, or until the tab is scrollable.
        var fillCompletely = false;
        for (var pass = 0; pass < 12; pass++)
        {
            if (Vm == null || Vm.DetailsPivotSelectedIndex != tabIndex)
                return;
            if (!fillCompletely && DisplayedCountFor(tabIndex) > 0 && IsTabContentScrollable())
            {
                return;
            }
            var before = DisplayedCountFor(tabIndex);
            AppendNextProgressiveChunk();
            if (DisplayedCountFor(tabIndex) == before)
                return;
            // The HeightRequest is a binding, so the list has to remeasure before it can be
            // judged against the viewport.
            await Task.Delay(90);
        }
    }

    private int DisplayedCountFor(int tabIndex)
    {
        if (Vm == null)
            return 0;
        return tabIndex switch
        {
            1 => DisplayedEpisodes.Count,
            2 => DisplayedEpisodes.Count,
            3 => DisplayedReviews.Count,
            4 => DisplayedRecommendations.Count,
            5 => DisplayedRelated.Count,
            6 => Vm.AnimeMode ? DisplayedCharacters.Count : DisplayedMangaCharacters.Count,
            7 => DisplayedStaff.Count,
            _ => 0
        };
    }

    private bool IsTabContentScrollable()
    {
        if (PageScroll == null)
            return false;
        var viewport = PageScroll.Height;
        if (viewport <= 0 || double.IsNaN(viewport))
            return false;
        var content = PageScroll.ContentSize.Height;
        if (content <= 0 || double.IsNaN(content))
            return false;
        // Two screens, not one. A single screen of content is technically scrollable, but the
        // Related grid's inner CollectionView wins the nested gesture arbitration and the page
        // stops after a few pixels, so on that tab the list has to already be long enough to
        // browse without the scroll carrying the load.
        return content > viewport * 2;
    }

    private async Task AnimateTabTransitionAsync(int direction)
    {
        if (TabContentHost == null)
            return;
        //Dimming the whole host before switching (Opacity 0.35 + a 28px slide) was the visible
        //half of "tapping a tab takes ages": the fade only starts once the new tab has already
        //been laid out, so the screen sat dimmed and offset for the whole layout pass. A short
        //slide alone reads as responsive and does not hide the content while it measures.
        var offset = direction < 0 ? -20 : 20;
        TabContentHost.TranslationX = offset;
        TabContentHost.Opacity = 1;
        await Task.WhenAll(
            TabContentHost.TranslateToAsync(0, 0, TabTransitionLength, Easing.CubicOut),
            TabContentHost.FadeToAsync(1, TabTransitionLength / 2));
    }

    private int? FindAdjacentVisibleTab(int current, int direction)
    {
        var next = direction < 0 ? current - 1 : current + 1;
        while (next >= 0 && next <= 7)
        {
            if (IsTabVisible(next))
                return next;
            next += direction < 0 ? -1 : 1;
        }
        return null;
    }

/// <summary>
        ///     Which tabs exist for the current entry. General and Details merged into one Overview,
        ///     so the indices shifted: 0 Overview, 1 Episodes, 2 OP/ED, 3 Reviews, 4
        ///     Recommendations, 5 Related, 6 Characters, 7 Staff. Movies have no episode list and
        ///     OP/ED hides itself until the entry actually has themes, which is why both of those
        ///     answer to the view model instead of to the media type alone.
        /// </summary>
        private bool IsTabVisible(int index)
        {
            if (Vm == null)
                return true;
            // Manga keeps Reviews (3), Recs (4) and Related (5); only Episodes (1), OP/ED (2)
            // and Staff (7) are anime-only. This has to agree with
            // ApplyTabStripVisibility*, or a tab answers as visible while its label is gone.
            if (!Vm.AnimeMode)
                return index is not (1 or 2);
            if (index == 2)
                return Vm.OpEdVisible;
            if (Vm.Type?.Equals("Movie", StringComparison.OrdinalIgnoreCase) == true)
                return index != 1;
            return true;
        }

        private int _lastScrolledTabIndex = -1;
        private int _lastAppliedActiveTab = -1;

        private Button[] GetTabButtons()
        {
            if (TabGeneral == null || TabEpisodes == null || TabOpEd == null || TabReviews == null ||
                TabRecs == null || TabRelated == null || TabCharacters == null || TabStaff == null)
                return null;
            return new[] { TabGeneral, TabEpisodes, TabOpEd, TabReviews, TabRecs, TabRelated, TabCharacters, TabStaff };
        }

        private void ApplyTabActiveState()
        {
            var selected = Vm?.DetailsPivotSelectedIndex ?? 0;
            ApplyPanelVisibility(selected);
            if (_lastAppliedActiveTab == selected)
                return;

            var buttons = GetTabButtons();
            if (buttons == null)
                return;
            _lastAppliedActiveTab = selected;
            for (var index = 0; index < buttons.Length; index++)
                TabChipHelper.ApplyStyle(buttons[index], index == selected, _pageScale);
            if (_lastScrolledTabIndex != selected)
            {
                _lastScrolledTabIndex = selected;
                Dispatcher.Dispatch(() =>
                {
                    var current = Vm?.DetailsPivotSelectedIndex ?? selected;
                    ScrollSelectedTabIntoView(current, buttons);
                });
            }
        }

        private void ScrollSelectedTabIntoView(int selectedIndex, Button[] buttons)
        {
            try
            {
                if (TabStripScroll == null || buttons == null || selectedIndex < 0 || selectedIndex >= buttons.Length)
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

                // Identify the first and last visible button
                var firstVisibleIndex = -1;
                var lastVisibleIndex = -1;
                for (var i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i] != null && buttons[i].IsVisible)
                    {
                        if (firstVisibleIndex == -1) firstVisibleIndex = i;
                        lastVisibleIndex = i;
                    }
                }

                double targetX;
                if (selectedIndex == firstVisibleIndex || selectedIndex == 0)
                {
                    targetX = 0;
                }
                else if (selectedIndex == lastVisibleIndex || selectedIndex >= buttons.Length - 1)
                {
                    targetX = maxScroll;
                }
                else
                {
                    var btn = buttons[selectedIndex];
                    if (btn == null || btn.Width <= 0)
                        return;
                    var btnCenter = paddingLeft + btn.X + (btn.Width / 2.0);
                    targetX = Math.Clamp(btnCenter - (viewport / 2.0), 0, maxScroll);
                }

                _ = SafeScrollToAsync(TabStripScroll, targetX, 0, true);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPlusSwipe", "strip scroll failed: " + ex.GetType().Name);
            }
        }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Services;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace MALPlus.Views;

public partial class DiscoverHomeTestPage : ContentPage
{
    private sealed class RailRenderState
    {
        public VerticalStackLayout Root { get; init; }
        public HorizontalStackLayout CardsHost { get; init; }
        public ScrollView Scroll { get; init; }
        public HomeRail Rail { get; set; }
        public int RenderedCount { get; set; }
        public bool Appending { get; set; }
    }

    private const int InitialRailCardCount = 5;
    private const int IncrementalRailCardBatch = 5;

    private readonly Dictionary<string, RailRenderState> _railViews = new();
    private readonly Queue<HomeRail> _pendingRailQueue = new();
    private bool _drainingRailQueue;
    private readonly List<(AnimeItemViewModel Vm, PropertyChangedEventHandler Handler)> _vmSubscriptions = new();
    private DiscoveryItem _dailyPickItem;
    private DiscoveryItem _dailyGemItem;
    private CancellationTokenSource _loadCts;
    private bool _hasLoadedOnce;
    private bool _isLoading;
    private bool _toolBusy;

    private int _appliedPicksColumns = -1;
    private int _appliedToolsColumns = -1;
    private long _suppressCardTapUntilTick;
    private RailRenderState _hoveredRail;

    public DiscoverHomeTestPage()
    {
        InitializeComponent();
#if WINDOWS
        HomeRefreshView.Content = null;
        PageRootGrid.Children.Remove(HomeRefreshView);
        PageRootGrid.Children.Insert(0, MainScroll);
#endif
        DailyPickPosterCard.LongPressed += async (_, ctx) => await HandleCardLongPressAsync(_dailyPickItem, ctx as AnimeItemViewModel);
        DailyGemPosterCard.LongPressed += async (_, ctx) => await HandleCardLongPressAsync(_dailyGemItem, ctx as AnimeItemViewModel);
        MainScroll.SizeChanged += (_, _) => UpdateResponsiveLayout(MainScroll.Width);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        UpdateResponsiveLayout(width);
    }

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0)
            return;

        int picksCols = width >= 760d ? 2 : 1;
        if (picksCols != _appliedPicksColumns && PicksGrid != null)
        {
            _appliedPicksColumns = picksCols;
            if (picksCols == 2)
            {
                PicksGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star)
                };
                PicksGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto)
                };
                Grid.SetRow(DailyPickPlaceholder, 0);
                Grid.SetColumn(DailyPickPlaceholder, 0);
                Grid.SetRow(DailyPickCard, 0);
                Grid.SetColumn(DailyPickCard, 0);
                Grid.SetRow(DailyGemPlaceholder, 0);
                Grid.SetColumn(DailyGemPlaceholder, 1);
                Grid.SetRow(DailyGemCard, 0);
                Grid.SetColumn(DailyGemCard, 1);
                DailyPickCard.VerticalOptions = LayoutOptions.Fill;
                DailyGemCard.VerticalOptions = LayoutOptions.Fill;
            }
            else
            {
                PicksGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition(GridLength.Star)
                };
                PicksGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto)
                };
                Grid.SetRow(DailyPickPlaceholder, 0);
                Grid.SetColumn(DailyPickPlaceholder, 0);
                Grid.SetRow(DailyPickCard, 0);
                Grid.SetColumn(DailyPickCard, 0);
                Grid.SetRow(DailyGemPlaceholder, 1);
                Grid.SetColumn(DailyGemPlaceholder, 0);
                Grid.SetRow(DailyGemCard, 1);
                Grid.SetColumn(DailyGemCard, 0);
                DailyPickCard.VerticalOptions = LayoutOptions.Start;
                DailyGemCard.VerticalOptions = LayoutOptions.Start;
            }
        }

        int toolsCols = width >= 1340d ? 7 : (width >= 680d ? 4 : 2);
        if (toolsCols != _appliedToolsColumns && ToolsGrid != null)
        {
            _appliedToolsColumns = toolsCols;
            var cols = new ColumnDefinitionCollection();
            for (int i = 0; i < toolsCols; i++)
                cols.Add(new ColumnDefinition(GridLength.Star));
            ToolsGrid.ColumnDefinitions = cols;

            if (toolsCols == 7)
            {
                ToolsGrid.RowDefinitions = new RowDefinitionCollection { new RowDefinition(GridLength.Auto) };
                SetToolPlacement(ToolCalMine, 0, 0);
                SetToolPlacement(ToolCalGlobal, 0, 1);
                SetToolPlacement(ToolRandAnime, 0, 2);
                SetToolPlacement(ToolRandManga, 0, 3);
                SetToolPlacement(ToolSeasonThemes, 0, 4);
                SetToolPlacement(ToolRandTheme, 0, 5);
                SetToolPlacement(ToolMalNews, 0, 6, colSpan: 1);
            }
            else if (toolsCols == 4)
            {
                ToolsGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto)
                };
                SetToolPlacement(ToolCalMine, 0, 0);
                SetToolPlacement(ToolCalGlobal, 0, 1);
                SetToolPlacement(ToolRandAnime, 0, 2);
                SetToolPlacement(ToolRandManga, 0, 3);
                SetToolPlacement(ToolSeasonThemes, 1, 0);
                SetToolPlacement(ToolRandTheme, 1, 1);
                SetToolPlacement(ToolMalNews, 1, 2, colSpan: 2);
            }
            else
            {
                ToolsGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(GridLength.Auto)
                };
                SetToolPlacement(ToolCalMine, 0, 0);
                SetToolPlacement(ToolCalGlobal, 0, 1);
                SetToolPlacement(ToolRandAnime, 1, 0);
                SetToolPlacement(ToolRandManga, 1, 1);
                SetToolPlacement(ToolSeasonThemes, 2, 0);
                SetToolPlacement(ToolRandTheme, 2, 1);
                SetToolPlacement(ToolMalNews, 3, 0, colSpan: 2);
            }
        }
    }

    private static void SetToolPlacement(BindableObject view, int row, int col, int colSpan = 1)
    {
        if (view == null)
            return;
        Grid.SetRow(view, row);
        Grid.SetColumn(view, col);
        Grid.SetColumnSpan(view, colSpan);
    }

    private static Color ThemeColor(string key, string fallbackHex) =>
        Application.Current?.Resources != null &&
        Application.Current.Resources.TryGetValue(key, out var res) &&
        res is Color color
            ? color
            : Color.FromArgb(fallbackHex);

    internal void HandleHostAppearing() => OnAppearing();

    internal void HandleHostDisappearing() => OnDisappearing();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshRailCardHeights();
        if (!_hasLoadedOnce && !_isLoading)
        {
            // Yield one UI frame so switching tabs paints immediately before mounting poster rails.
            Dispatcher.Dispatch(() =>
            {
                if (!_hasLoadedOnce && !_isLoading)
                    _ = LoadFeedAsync(forceRefresh: false);
            });
        }
    }

    private void RefreshRailCardHeights()
    {
        if (_railViews.Count == 0)
            return;

        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var targetHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        foreach (var entry in _railViews.Values)
        {
            foreach (var child in entry.CardsHost.Children)
            {
                if (child is AnimePosterCard card && Math.Abs(card.HeightRequest - targetHeight) > 0.5)
                    card.HeightRequest = targetHeight;
            }
        }
    }

    private async void OnPullRefreshing(object sender, EventArgs e)
    {
        await LoadFeedAsync(forceRefresh: true);
    }

    private async Task LoadFeedAsync(bool forceRefresh)
    {
        if (_isLoading)
        {
            HomeRefreshView.IsRefreshing = false;
            return;
        }

        _isLoading = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        if (forceRefresh)
        {
            ClearVmSubscriptions();
            _pendingRailQueue.Clear();
            _drainingRailQueue = false;
            RailsHost.Children.Clear();
            _railViews.Clear();
        }

        if (_dailyPickItem == null)
            DailyPickPlaceholder.IsVisible = true;
        if (_dailyGemItem == null)
            DailyGemPlaceholder.IsVisible = true;

        try
        {
            var animeLib = await EnsureAnimeLibraryAsync();
            var mangaLib = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedMangaItemAbstractions;
            if (ct.IsCancellationRequested)
                return;

            await HomeDiscoveryService.LoadHomeFeedAsync(
                animeLib,
                mangaLib,
                forceRefresh,
                rail => MainThread.BeginInvokeOnMainThread(() => EnqueueRail(rail)),
                pick => MainThread.BeginInvokeOnMainThread(() => RenderDailyPick(pick)),
                gem => MainThread.BeginInvokeOnMainThread(() => RenderDailyGem(gem)),
                ct);

            _hasLoadedOnce = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("DiscoverHomeTest LoadFeed failed: " + ex);
        }
        finally
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                DailyPickPlaceholder.IsVisible = false;
                DailyGemPlaceholder.IsVisible = false;
                HomeRefreshView.IsRefreshing = false;
                if (!_drainingRailQueue && _pendingRailQueue.Count == 0 && ToolsSection != null)
                    ToolsSection.IsVisible = true;
            });
            _isLoading = false;
        }
    }

    private static async Task<IReadOnlyList<AnimeItemAbstraction>> EnsureAnimeLibraryAsync()
    {
        var storage = ResourceLocator.AnimeLibraryDataStorage;
        var items = storage?.AllLoadedAnimeItemAbstractions;
        if (items != null && items.Count > 0)
            return items;

        if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName))
        {
            try
            {
                await ViewModelLocator.AnimeList.FetchData(false, AnimeListWorkModes.Anime);
                items = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions;
            }
            catch
            {
            }
        }
        return items ?? new List<AnimeItemAbstraction>();
    }

    private void RenderDailyPick(DiscoveryItem item)
    {
        if (item == null)
            return;

        _dailyPickItem = item;
        DailyPickPlaceholder.IsVisible = false;
        DailyPickBadgeLabel.Text = string.Equals(item.ReasonBadge, "TODAY'S TOP", StringComparison.OrdinalIgnoreCase)
            ? "TODAY'S TOP"
            : "TODAY'S PICK";
        PopulatePosterCard(DailyPickPosterCard, item, includeTitleOverlay: false);
        ApplySpotlightScore(DailyPickScoreBadge, DailyPickScoreLabel, item);
        DailyPickTitleLabel.Text = item.Title ?? string.Empty;
        DailyPickMetaLabel.Text = BuildSpotlightMeta(item);
        DailyPickSynopsisLabel.Text = item.Synopsis ?? string.Empty;
        DailyPickSynopsisLabel.IsVisible = !string.IsNullOrWhiteSpace(item.Synopsis);
        DailyPickCard.IsVisible = true;
    }

    private void RenderDailyGem(DiscoveryItem item)
    {
        if (item == null)
            return;

        _dailyGemItem = item;
        DailyGemPlaceholder.IsVisible = false;
        PopulatePosterCard(DailyGemPosterCard, item, includeTitleOverlay: false);
        ApplySpotlightScore(DailyGemScoreBadge, DailyGemScoreLabel, item);
        DailyGemTitleLabel.Text = item.Title ?? string.Empty;
        DailyGemMetaLabel.Text = BuildSpotlightMeta(item);
        DailyGemSynopsisLabel.Text = item.Synopsis ?? string.Empty;
        DailyGemSynopsisLabel.IsVisible = !string.IsNullOrWhiteSpace(item.Synopsis);
        DailyGemCard.IsVisible = true;
    }

    private static void ApplySpotlightScore(Border badge, Label label, DiscoveryItem item)
    {
        if (badge == null || label == null)
            return;

        if (item != null && item.Score > 0)
        {
            label.Text = $"{item.Score:0.00}";
            badge.IsVisible = true;
        }
        else
        {
            badge.IsVisible = false;
        }
    }

    private static string BuildSpotlightMeta(DiscoveryItem item)
    {
        var parts = new List<string>();
        if (item.Year > 0)
            parts.Add(item.Year.ToString(CultureInfo.InvariantCulture));
        if (item.AllEpisodes > 0)
            parts.Add($"{item.AllEpisodes} eps");
        if (item.Genres != null && item.Genres.Count > 0)
            parts.Add(item.Genres[0]);
        return string.Join(" · ", parts);
    }

    private void EnqueueRail(HomeRail rail)
    {
        if (rail == null || rail.Items == null || rail.Items.Count == 0)
            return;

        // First two rails sit near the fold and mount immediately; deeper rails yield across UI frames.
        if (rail.DisplayOrder <= 1 && !_drainingRailQueue)
        {
            ApplyRail(rail);
            return;
        }

        _pendingRailQueue.Enqueue(rail);
        if (_drainingRailQueue)
            return;

        _drainingRailQueue = true;
        Dispatcher.Dispatch(DrainNextQueuedRail);
    }

    private void DrainNextQueuedRail()
    {
        if (_pendingRailQueue.Count == 0)
        {
            _drainingRailQueue = false;
            if (ToolsSection != null)
                ToolsSection.IsVisible = true;
            return;
        }

        var next = _pendingRailQueue.Dequeue();
        ApplyRail(next);

        if (_pendingRailQueue.Count > 0)
            Dispatcher.Dispatch(DrainNextQueuedRail);
        else
        {
            _drainingRailQueue = false;
            if (ToolsSection != null)
                ToolsSection.IsVisible = true;
        }
    }

    private void ApplyRail(HomeRail rail)
    {
        if (rail == null || rail.Items == null || rail.Items.Count == 0)
            return;

        if (_railViews.TryGetValue(rail.Id, out var existing))
        {
            if (existing.Rail?.Items != null &&
                existing.Rail.Items.Count == rail.Items.Count &&
                existing.Rail.Items.Zip(rail.Items, (a, b) => a.Id == b.Id && string.Equals(a.ReasonBadge, b.ReasonBadge, StringComparison.Ordinal)).All(same => same))
            {
                return;
            }

            existing.CardsHost.Children.Clear();
            existing.Rail = rail;
            var initial = OperatingSystem.IsWindows()
                ? rail.Items.Count
                : Math.Min(InitialRailCardCount, rail.Items.Count);
            for (int i = 0; i < initial; i++)
                existing.CardsHost.Children.Add(BuildAppPosterCard(rail.Items[i]));
            existing.RenderedCount = initial;
            EnsureRailFillsViewport(existing);
            return;
        }

        var accent = Color.TryParse(rail.AccentHex, out var parsedAccent)
            ? parsedAccent
            : ThemeColor("EmAccent", "#0066FF");

        var cardsHost = new HorizontalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(0, 2, 0, 4)
        };
        var initialCount = OperatingSystem.IsWindows()
            ? rail.Items.Count
            : Math.Min(InitialRailCardCount, rail.Items.Count);
        for (int i = 0; i < initialCount; i++)
            cardsHost.Children.Add(BuildAppPosterCard(rail.Items[i]));

        var hScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = cardsHost
        };

        var titleLabel = new Label
        {
            Text = rail.Title,
            FontFamily = "InterBold",
            FontSize = 17,
            TextColor = ThemeColor("BrushText", "#FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };

        var headerLeft = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            VerticalOptions = LayoutOptions.Center
        };
        headerLeft.Add(new BoxView
        {
            WidthRequest = 3,
            HeightRequest = 18,
            CornerRadius = 2,
            Color = accent,
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);
        headerLeft.Add(titleLabel, 1, 0);

        var root = new VerticalStackLayout
        {
            Spacing = 9,
            Children = { headerLeft, hScroll }
        };

        var state = new RailRenderState
        {
            Root = root,
            CardsHost = cardsHost,
            Scroll = hScroll,
            Rail = rail,
            RenderedCount = initialCount
        };

        hScroll.Scrolled += (_, args) =>
        {
            if (state.RenderedCount >= state.Rail.Items.Count || state.Appending)
                return;

            var viewportW = hScroll.Width > 0 ? hScroll.Width : 360;
            if (args.ScrollX + viewportW >= hScroll.ContentSize.Width - 260)
                AppendNextRailCards(state, IncrementalRailCardBatch);
        };

        hScroll.SizeChanged += (_, _) => EnsureRailFillsViewport(state);
#if WINDOWS
        AttachDesktopCarouselHandlers(hScroll, state);
#endif

        _railViews[rail.Id] = state;
        InsertRailSorted(root);
        EnsureRailFillsViewport(state);
        if (ToolsSection != null && !_drainingRailQueue && _pendingRailQueue.Count == 0 && !_isLoading)
            ToolsSection.IsVisible = true;
    }

#if WINDOWS
    internal bool TryScrollFocusedOrVisibleRail(int direction)
    {
        if (direction == 0 || _railViews.Count == 0)
            return false;

        RailRenderState target = _hoveredRail;
        if (target == null || target.Scroll == null || !_railViews.ContainsValue(target))
        {
            var scrollY = MainScroll?.ScrollY ?? 0;
            target = _railViews.Values
                .Where(r => r.Root != null && r.Scroll != null && r.Scroll.ContentSize.Width > r.Scroll.Width + 4)
                .OrderBy(r =>
                {
                    var y = r.Root.Y + (RailsHost?.Y ?? 0);
                    return y + r.Root.Height < scrollY ? double.MaxValue / 2 + Math.Abs(scrollY - y) : Math.Abs(y - scrollY);
                })
                .FirstOrDefault();
        }

        if (target?.Scroll?.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer sv || sv.ScrollableWidth <= 1)
            return false;

        var step = Math.Max(280d, sv.ViewportWidth * 0.45d);
        var nextX = Math.Clamp(sv.HorizontalOffset + direction * step, 0d, sv.ScrollableWidth);
        sv.ChangeView(nextX, null, null, disableAnimation: false);
        return true;
    }

    private void AttachDesktopCarouselHandlers(ScrollView hScroll, RailRenderState state)
    {
        void Hook()
        {
            if (hScroll.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer sv)
                return;

            sv.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.HorizontalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.IsVerticalRailEnabled = false;
            sv.IsVerticalScrollChainingEnabled = true;

            bool isPointerDown = false;
            bool isDragging = false;
            double dragStartX = 0;
            double dragStartOffset = 0;

            sv.PointerEntered += (_, _) => _hoveredRail = state;
            sv.PointerExited += (_, _) =>
            {
                if (ReferenceEquals(_hoveredRail, state))
                    _hoveredRail = null;
            };

            sv.PointerWheelChanged += (_, args) =>
            {
                try
                {
                    var props = args.GetCurrentPoint(sv)?.Properties;
                    if (props == null)
                        return;

                    var shiftDown = Microsoft.UI.Input.InputKeyboardSource
                        .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

                    if (props.IsHorizontalMouseWheel || shiftDown)
                    {
                        if (sv.ScrollableWidth > 1)
                        {
                            var delta = props.MouseWheelDelta;
                            var targetX = Math.Clamp(sv.HorizontalOffset - delta * 0.9d, 0d, sv.ScrollableWidth);
                            sv.ChangeView(targetX, null, null, disableAnimation: true);
                            args.Handled = true;
                        }
                        return;
                    }

                    if (MainScroll?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer mainSv && mainSv.ScrollableHeight > 1)
                    {
                        var deltaY = -props.MouseWheelDelta * 0.9d;
                        var nextY = Math.Clamp(mainSv.VerticalOffset + deltaY, 0d, mainSv.ScrollableHeight);
                        mainSv.ChangeView(null, nextY, null, disableAnimation: true);
                        args.Handled = true;
                    }
                }
                catch { }
            };

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
                {
                    var pt = args.GetCurrentPoint(sv);
                    if (pt?.Properties?.IsLeftButtonPressed != true)
                        return;
                    isPointerDown = true;
                    isDragging = false;
                    dragStartX = pt.Position.X;
                    dragStartOffset = sv.HorizontalOffset;
                }), handledEventsToo: true);

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
                {
                    if (!isPointerDown)
                        return;
                    var pt = args.GetCurrentPoint(sv);
                    if (pt?.Properties?.IsLeftButtonPressed != true)
                    {
                        isPointerDown = false;
                        isDragging = false;
                        return;
                    }

                    var dx = pt.Position.X - dragStartX;
                    if (!isDragging && Math.Abs(dx) > 6d)
                    {
                        isDragging = true;
                        sv.CapturePointer(args.Pointer);
                    }

                    if (isDragging && sv.ScrollableWidth > 0)
                    {
                        var nextX = Math.Clamp(dragStartOffset - dx, 0d, sv.ScrollableWidth);
                        sv.ChangeView(nextX, null, null, disableAnimation: true);
                        args.Handled = true;
                    }
                }), handledEventsToo: true);

            void EndDrag(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
            {
                if (!isPointerDown)
                    return;
                if (isDragging)
                {
                    _suppressCardTapUntilTick = Environment.TickCount64 + 240;
                    try { sv.ReleasePointerCapture(args.Pointer); } catch { }
                    args.Handled = true;
                }
                isPointerDown = false;
                isDragging = false;
            }

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), handledEventsToo: true);
            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerCanceledEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), handledEventsToo: true);
        }

        if (hScroll.Handler != null)
            Hook();
        else
            hScroll.HandlerChanged += (_, _) => Hook();
    }
#endif

    private void EnsureRailFillsViewport(RailRenderState state)
    {
        if (state == null || state.Rail?.Items == null || state.RenderedCount >= state.Rail.Items.Count)
            return;

        var viewportW = state.Scroll?.Width > 0 ? state.Scroll.Width : (MainScroll?.Width > 0 ? MainScroll.Width : 0);
        if (viewportW <= 0)
            return;

        var cardStep = Math.Round(AnimePosterGrid.DefaultCellHeight * AnimePosterGrid.PosterAspect) + 10d;
        var needed = (int)Math.Ceiling((viewportW + 240d) / cardStep);
        if (needed > state.RenderedCount)
            AppendNextRailCards(state, needed - state.RenderedCount);
    }

    private void AppendNextRailCards(RailRenderState state, int batchSize)
    {
        if (state == null || state.Appending || state.Rail?.Items == null)
            return;
        if (state.RenderedCount >= state.Rail.Items.Count)
            return;

        state.Appending = true;
        try
        {
            var end = Math.Min(state.Rail.Items.Count, state.RenderedCount + batchSize);
            for (int i = state.RenderedCount; i < end; i++)
                state.CardsHost.Children.Add(BuildAppPosterCard(state.Rail.Items[i]));
            state.RenderedCount = end;
        }
        finally
        {
            state.Appending = false;
        }
    }

    private void InsertRailSorted(VerticalStackLayout railRoot)
    {
        var orderedRoots = _railViews.Values
            .OrderBy(v => v.Rail.DisplayOrder)
            .Select(v => v.Root)
            .ToList();
        var targetIndex = orderedRoots.IndexOf(railRoot);
        if (targetIndex < 0 || targetIndex >= RailsHost.Children.Count)
            RailsHost.Children.Add(railRoot);
        else
            RailsHost.Children.Insert(targetIndex, railRoot);
    }

    private View BuildAppPosterCard(DiscoveryItem item)
    {
        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        var posterCard = new AnimePosterCard
        {
            IsStandalone = true,
            CornerRadius = 10,
            WidthRequest = cellWidth,
            HeightRequest = cellHeight,
            TitleOverlay = true,
            BadgeVisible = true
        };
        PopulatePosterCard(posterCard, item, includeTitleOverlay: true);

        posterCard.LongPressed += async (_, ctx) => await HandleCardLongPressAsync(item, ctx as AnimeItemViewModel);

        var cardTap = new TapGestureRecognizer();
        cardTap.Tapped += async (_, _) =>
        {
            if (Environment.TickCount64 < _suppressCardTapUntilTick)
                return;
            await NavigateToDetailsAsync(item);
        };
        posterCard.GestureRecognizers.Add(cardTap);

        return posterCard;
    }

    private void PopulatePosterCard(AnimePosterCard posterCard, DiscoveryItem item, bool includeTitleOverlay)
    {
        var vm = AnimeItemFactory.CreateFromDiscovery(item);
        if (vm != null && (vm.Airing || string.Equals(item.ReasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase) || vm.MyStatus == AnimeStatus.Watching))
            vm.RefreshTimeTillNextAirInBackground();

        var isAiringToday = string.Equals(item.ReasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase);
        var bottomAirTag = !string.IsNullOrWhiteSpace(vm?.BottomAirTag)
            ? vm.BottomAirTag
            : (isAiringToday ? "● Airing today" : null);

        var accentColor = !string.IsNullOrWhiteSpace(vm?.LibraryBadgeAccentColor) &&
                          Color.TryParse(vm.LibraryBadgeAccentColor, out var parsedColor)
            ? parsedColor
            : Colors.White;

        posterCard.BindingContext = vm;
        posterCard.PosterUrl = vm?.ImgUrl ?? item.ImgUrl;
        posterCard.Title = item.Title ?? string.Empty;
        posterCard.TitleOverlay = includeTitleOverlay;
        posterCard.TypeTag = !string.IsNullOrWhiteSpace(vm?.TypeTag) ? vm.TypeTag : (Settings.ShowFormatTag ? item.Type : null);
        posterCard.ScoreTag = !string.IsNullOrWhiteSpace(vm?.CardScore)
            ? vm.CardScore
            : (Settings.PosterScoreDisplay == 0 && item.Score > 0 ? item.Score.ToString("0.00", CultureInfo.InvariantCulture) : null);
        posterCard.SeasonTag = vm?.SeasonTag;
        posterCard.BottomAirTag = bottomAirTag;
        posterCard.BadgeVisible = true;
        posterCard.BadgeAccent = vm?.LibraryBadgeAccent;
        posterCard.BadgeAccentColor = accentColor;
        posterCard.BadgeMain = vm?.LibraryBadgeMain;

        if (vm != null)
        {
            PropertyChangedEventHandler handler = (_, args) =>
            {
                if (args.PropertyName == nameof(AnimeItemViewModel.BottomAirTag) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccent) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccentColor))
                {
                    MainThread.BeginInvokeOnMainThread(() => SyncPosterCardFromVm(posterCard, vm, isAiringToday));
                }
            };
            vm.PropertyChanged += handler;
            _vmSubscriptions.Add((vm, handler));
        }
    }

    private void ClearVmSubscriptions()
    {
        foreach (var (vm, handler) in _vmSubscriptions)
            vm.PropertyChanged -= handler;
        _vmSubscriptions.Clear();
    }

    private static void SyncPosterCardFromVm(AnimePosterCard card, AnimeItemViewModel vm, bool isAiringToday)
    {
        if (card == null || vm == null)
            return;

        card.BottomAirTag = !string.IsNullOrWhiteSpace(vm.BottomAirTag)
            ? vm.BottomAirTag
            : (isAiringToday ? "● Airing today" : null);
        card.BadgeAccent = vm.LibraryBadgeAccent;
        card.BadgeMain = vm.LibraryBadgeMain;
        if (!string.IsNullOrWhiteSpace(vm.LibraryBadgeAccentColor) &&
            Color.TryParse(vm.LibraryBadgeAccentColor, out var accentColor))
        {
            card.BadgeAccentColor = accentColor;
        }
    }

    private async Task HandleCardLongPressAsync(DiscoveryItem item, AnimeItemViewModel vm)
    {
        if (item == null)
            return;

        var rows = new List<OptionsSheetItem>
        {
            new("Open details", "icon_anime")
        };

        if (vm != null && vm.IsOnMyList && vm.IncrementEpsVisibility)
            rows.Add(new("Mark +1 episode", "icon_episodes"));

        if (vm != null)
            rows.Add(new("Open in browser", "icon_search"));

        var picked = await OptionsSheetHost.PickAsync(item.Title, null, rows);
        if (string.IsNullOrEmpty(picked))
            return;

        if (picked == "Open details")
            await NavigateToDetailsAsync(item);
        else if (picked == "Mark +1 episode" && vm != null)
            vm.IncrementWatchedCommand.Execute(null);
        else if (picked == "Open in browser" && vm != null)
            vm.OpenInMALCommand.Execute(null);
    }

    private async Task NavigateToDetailsAsync(DiscoveryItem item)
    {
        if (item == null || item.Id <= 0)
            return;

        try
        {
            MauiDetailsNavigationHandoff.Set(new AnimeDetailsPageNavigationArgs(
                item.Id,
                item.Title ?? string.Empty,
                null,
                null,
                null)
            {
                AnimeMode = !item.IsManga,
                Source = PageIndex.PageDiscover
            });

            var qs = item.IsManga ? "&manga=true" : "";
            await Shell.Current.GoToAsync(
                $"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? string.Empty)}{qs}");
        }
        catch
        {
        }
    }

    // ---------- Today's Picks & Explore Tools ----------

    private async void OnDailyPickTapped(object sender, EventArgs e)
    {
        await NavigateToDetailsAsync(_dailyPickItem);
    }

    private async void OnDailyGemCardTapped(object sender, EventArgs e)
    {
        await NavigateToDetailsAsync(_dailyGemItem);
    }

    private async void OnNewsTapped(object sender, EventArgs e)
    {
        try { await Shell.Current.GoToAsync("articles?mode=News"); } catch { }
    }

    private async void OnUpcomingAllTapped(object sender, EventArgs e)
    {
        try { await Shell.Current.GoToAsync("calendar?mode=global"); } catch { }
    }

    private async void OnUpcomingMineTapped(object sender, EventArgs e)
    {
        try { await Shell.Current.GoToAsync("calendar?mode=mine"); } catch { }
    }

    private async void OnRandomAnimeTapped(object sender, EventArgs e) => await JumpToRandomAsync(false);

    private async void OnRandomMangaTapped(object sender, EventArgs e) => await JumpToRandomAsync(true);

    private async void OnRandomAnimeFiltersTapped(object sender, EventArgs e) => await RandomDiscoveryService.EditFilterAsync(false);

    private async void OnRandomMangaFiltersTapped(object sender, EventArgs e) => await RandomDiscoveryService.EditFilterAsync(true);

    private async Task JumpToRandomAsync(bool manga)
    {
        if (_toolBusy)
            return;
        _toolBusy = true;
        ToolSpinner.IsRunning = true;
        try
        {
            var item = await RandomDiscoveryService.PickRandomAsync(manga);
            if (item == null)
            {
                await OptionsSheetHost.ConfirmAsync("", "Nothing matched those filters.", "OK");
                return;
            }
            var qs = manga ? "&manga=true&random=true" : "&random=true";
            await Shell.Current.GoToAsync($"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? "")}{qs}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
            ToolSpinner.IsRunning = false;
        }
    }

    private async void OnSeasonThemesTapped(object sender, EventArgs e)
    {
        if (_toolBusy)
            return;
        _toolBusy = true;
        try
        {
            var now = SeasonYearSelector.AiringSeasonNow();
            await Shell.Current.GoToAsync(
                $"seasonthemes?year={DateTime.UtcNow.Year}&season={SeasonYearSelector.SeasonName(now).ToLowerInvariant()}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
        }
    }

    private async void OnRandomThemeTapped(object sender, EventArgs e)
    {
        if (_toolBusy)
            return;
        _toolBusy = true;
        ToolSpinner.IsRunning = true;
        try
        {
            var theme = await AnimeThemesHelper.GetRandomThemeAsync();
            if (string.IsNullOrEmpty(theme?.Url))
            {
                await OptionsSheetHost.ConfirmAsync("", "AnimeThemes returned no theme.", "OK");
                return;
            }

            var animeName = await AnimeThemesHelper.GetAnimeNameAsync(theme.AnimeSlug);
            await Shell.Current.GoToAsync(
                $"randomtheme?slug={Uri.EscapeDataString(theme.AnimeSlug ?? "")}" +
                $"&anime={Uri.EscapeDataString(animeName ?? "")}" +
                $"&song={Uri.EscapeDataString(theme.SongTitle ?? "")}" +
                $"&slot={Uri.EscapeDataString(theme.Type + " " + theme.Sequence)}" +
                $"&url={Uri.EscapeDataString(theme.Url)}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
            ToolSpinner.IsRunning = false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Library;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace MALPlus.Views;

public partial class DiscoverHomePage
{
    private void ApplyRail(HomeRail rail)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { ApplyRailCore(rail); }
        finally
        {
            if (sw.ElapsedMilliseconds > 120)
                MALPlus.Services.AppLog.Warn("Perf", $"discover-applyrail {sw.ElapsedMilliseconds}ms items={rail?.Items?.Count ?? 0}");
        }
    }

    private void ApplyRailCore(HomeRail rail)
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
#if DEBUG
            RecordSmokeEvent($"railUpdate:{rail.Id}({rail.Items.Count})");
#endif

            var oldItems = existing.Rail?.Items;
            existing.Rail = rail;
#if ANDROID
            if (existing.NativeRailAdapter != null)
            {
                var updatedItems = BuildDiscoverRailItems(rail.Items, rail.IsFromLibrary);
                existing.NativeItems = updatedItems;
                var d = (float)GetDisplayDensity();
                var cw = Math.Round(AnimePosterGrid.ZoomedListCellWidth);
                var ch = cw / AnimePosterGrid.PosterAspect + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cw) : 0d);
                existing.NativeRailAdapter.Update(updatedItems, (int)Math.Round(cw * d), (int)Math.Round(ch * d));
                return;
            }
#elif !WINDOWS
            if (existing.RailCollection != null)
            {
                existing.RailCollection.ItemsSource = BuildDiscoverRailItems(rail.Items, rail.IsFromLibrary);
                return;
            }
#endif
            var targetCount = Math.Min(Math.Max(existing.RenderedCount, InitialRailCardCount), rail.Items.Count);
            for (int i = 0; i < targetCount; i++)
            {
                var nextItem = rail.Items[i];
                if (i < existing.CardsHost.Children.Count &&
                    existing.CardsHost.Children[i] is AnimePosterCard existingCard &&
                    oldItems != null && i < oldItems.Count && oldItems[i].Id == nextItem.Id)
                {
                    if (!string.Equals(oldItems[i].ReasonBadge, nextItem.ReasonBadge, StringComparison.Ordinal))
                        PopulatePosterCard(existingCard, nextItem, includeTitleOverlay: true);
                }
                else if (i < existing.CardsHost.Children.Count)
                {
                    existing.CardsHost.Children[i] = BuildAppPosterCard(nextItem);
                }
                else
                {
                    existing.CardsHost.Children.Add(BuildAppPosterCard(nextItem));
                }
            }
            while (existing.CardsHost.Children.Count > targetCount)
                existing.CardsHost.Children.RemoveAt(existing.CardsHost.Children.Count - 1);
            existing.RenderedCount = targetCount;
            EnsureRailFillsViewport(existing);
            return;
        }
#if DEBUG
        RecordSmokeEvent($"railPaint:{rail.Id}({rail.Items.Count})");
#endif

        var accent = ThemeColor("EmAccent", "#0066FF");

#if !WINDOWS
        var cellWidth = Math.Round(AnimePosterGrid.ZoomedListCellWidth);
        var posterHeight = cellWidth / AnimePosterGrid.PosterAspect;
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);
        var railItems = BuildDiscoverRailItems(rail.Items, rail.IsFromLibrary);

        var railCollection = new CollectionView
        {
            HeightRequest = cellHeight + 6d,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            SelectionMode = SelectionMode.None,
#if !ANDROID
            ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal)
            {
                ItemSpacing = 10d * Settings.PosterGridZoom
            },
            ItemTemplate = CreateDiscoverRailCardTemplate(),
            ItemsSource = railItems
#endif
        };

#if ANDROID
        var nativeRailAdapter = new MALPlus.Platforms.Android.Cards.NativeHorizontalRailAdapter(
            binder: obj =>
            {
                var ci = obj as DiscoverRailCardItem;
                if (ci == null)
                    return default;
                return new MALPlus.Platforms.Android.Cards.PosterCardData
                {
                    PosterUrl = ci.PosterUrl,
                    Title = ci.Title ?? string.Empty,
                    TypeTag = ci.TypeTag,
                    ScoreTag = ci.ScoreTag,
                    SeasonTag = ci.SeasonTag,
                    BottomAirTag = ci.BottomAirTag,
                    BadgeAccent = ci.BadgeAccent,
                    BadgeMain = ci.BadgeMain,
                    QuickStepEnabled = false,
                    TitleOverlay = true,
                    ExplicitCornerRadiusDp = 10f,
                    Tag = ci,
                    Vm = ci.Vm
                };
            },
            vmGetter: obj => (obj as DiscoverRailCardItem)?.Vm,
            onTap: async obj =>
            {
                if (Environment.TickCount64 < _suppressCardTapUntilTick)
                    return;
                if (obj is DiscoverRailCardItem cardItem)
                    await NavigateToDetailsAsync(cardItem.Item);
            },
            onLongPress: async obj =>
            {
                if (obj is DiscoverRailCardItem cardItem)
                    await HandleCardLongPressAsync(cardItem.Item, cardItem.Vm);
            });
        var nativeRailSpacing = new MALPlus.Platforms.Android.Cards.NativeHorizontalSpacingDecoration();
        var densityF = (float)GetDisplayDensity();
        nativeRailSpacing.SpacingPx = (int)Math.Round(10d * Settings.PosterGridZoom * densityF);
        nativeRailAdapter.Update(railItems, (int)Math.Round(cellWidth * densityF), (int)Math.Round(cellHeight * densityF));

        railCollection.HandlerChanged += (_, _) =>
        {
            if (railCollection.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
            {
                rv.HasFixedSize = true;
                rv.SetItemViewCacheSize(8);
                rv.GetRecycledViewPool()?.SetMaxRecycledViews(0, 12);
                rv.SetItemAnimator(null);
                rv.OverScrollMode = Android.Views.OverScrollMode.Never;
                rv.SetLayoutManager(new AndroidX.RecyclerView.Widget.LinearLayoutManager(rv.Context, AndroidX.RecyclerView.Widget.LinearLayoutManager.Horizontal, false));
                while (rv.ItemDecorationCount > 0)
                    rv.RemoveItemDecorationAt(0);
                rv.AddItemDecoration(nativeRailSpacing);
                rv.SetAdapter(nativeRailAdapter);
            }
        };
#endif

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
        var sectionBar = new BoxView
        {
            WidthRequest = 3,
            HeightRequest = 18,
            CornerRadius = 2,
            VerticalOptions = LayoutOptions.Center
        };
        sectionBar.SetDynamicResource(BoxView.ColorProperty, "EmAccent");
        headerLeft.Add(sectionBar, 0, 0);
        headerLeft.Add(titleLabel, 1, 0);

        var root = new VerticalStackLayout
        {
            Spacing = 9,
            Children = { headerLeft, railCollection }
        };

        var state = new RailRenderState
        {
            Root = root,
            RailCollection = railCollection,
#if ANDROID
            NativeRailAdapter = nativeRailAdapter,
            NativeRailSpacing = nativeRailSpacing,
            NativeItems = railItems,
#endif
            Rail = rail,
            RenderedCount = railItems.Count
        };

        _railViews[rail.Id] = state;
        if (rail.Id == "continue")
        {
            ContinueHost.Children.Add(root);
            StartupTrace.TryMarkOnce("discover-continue-bound");
            TryMarkDiscoverReady();
        }
        else
        {
            InsertRailSorted(root);
            if (rail.Id == "foryou")
            {
                StartupTrace.TryMarkOnce("discover-foryou-bound");
                TryMarkDiscoverReady();
            }
        }
#else
        var cardsHost = new HorizontalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(0, 2, 0, 4)
        };
        var initialCount = Math.Min(InitialRailCardCount, rail.Items.Count);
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
        var sectionBar = new BoxView
        {
            WidthRequest = 3,
            HeightRequest = 18,
            CornerRadius = 2,
            VerticalOptions = LayoutOptions.Center
        };
        sectionBar.SetDynamicResource(BoxView.ColorProperty, "EmAccent");
        headerLeft.Add(sectionBar, 0, 0);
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
        AttachDesktopCarouselHandlers(hScroll, state);

        _railViews[rail.Id] = state;
        if (rail.Id == "continue")
        {
            ContinueHost.Children.Add(root);
            StartupTrace.TryMarkOnce("discover-continue-bound");
            TryMarkDiscoverReady();
        }
        else
        {
            InsertRailSorted(root);
            if (rail.Id == "foryou")
            {
                StartupTrace.TryMarkOnce("discover-foryou-bound");
                TryMarkDiscoverReady();
            }
        }
        EnsureRailFillsViewport(state);
#endif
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

    private void AttachDesktopCarouselHandlers(ScrollView hScroll, RailRenderState state = null)
    {
        if (hScroll == null)
            return;

        void Hook()
        {
            if (hScroll.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer sv)
                return;

            sv.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.HorizontalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.HorizontalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.IsVerticalRailEnabled = false;
            sv.IsHorizontalRailEnabled = false;
            sv.IsHorizontalScrollChainingEnabled = false;
            sv.IsVerticalScrollChainingEnabled = true;

            // Mouse drag: WinUI only pans on touch by default, so the shelf could not be dragged
            // with the pointer even though that is the obvious gesture on desktop. TranslateX
            // manipulations also cover the mouse, and the delta is applied to the offset the
            // gesture started from so the rail follows the pointer exactly.
            sv.ManipulationMode = Microsoft.UI.Xaml.Input.ManipulationModes.TranslateX;
            double manipulationStartOffset = 0;

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.ManipulationStartingEvent,
                new Microsoft.UI.Xaml.Input.ManipulationStartingEventHandler((_, _) =>
                {
                    manipulationStartOffset = sv.HorizontalOffset;
                }), handledEventsToo: true);

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.ManipulationDeltaEvent,
                new Microsoft.UI.Xaml.Input.ManipulationDeltaEventHandler((_, args) =>
                {
                    if (sv.ScrollableWidth <= 0 || Math.Abs(args.Cumulative.Translation.X) <= 6)
                        return;
                    var target = Math.Clamp(manipulationStartOffset - args.Cumulative.Translation.X,
                        0d, sv.ScrollableWidth);
                    sv.ChangeView(target, null, null, disableAnimation: true);
                    _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                    args.Handled = true;
                }), handledEventsToo: true);

            bool isPointerDown = false;
            bool isDragging = false;
            double dragStartX = 0;
            double dragStartOffset = 0;

            sv.PointerEntered += (_, _) =>
            {
                if (state != null)
                    _hoveredRail = state;
            };
            sv.PointerExited += (_, _) =>
            {
                if (state != null && ReferenceEquals(_hoveredRail, state))
                    _hoveredRail = null;
            };

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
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
                        mainSv.ChangeView(null, nextY, null, disableAnimation: false);
                        args.Handled = true;
                    }
                }
                catch { }
            }), handledEventsToo: true);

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
                    if (!isDragging && Math.Abs(dx) > 8d)
                    {
                        isDragging = true;
                        sv.CapturePointer(args.Pointer);
                        // The card's Tapped is raised by the child before this parent handler
                        // ever sees the release, so marking the suppression on release is too
                        // late: the drag had already opened the details page. Mark it here,
                        // the instant the drag is recognised.
                        _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                    }

                    if (isDragging && sv.ScrollableWidth > 0)
                    {
                        var nextX = Math.Clamp(dragStartOffset - dx, 0d, sv.ScrollableWidth);
                        sv.ChangeView(nextX, null, null, disableAnimation: true);
                        args.Handled = true;
                    }

                    if (isDragging)
                    {
                        // Keep the window alive for as long as the drag lasts: the long-press
                        // recognizer fires half a second into the gesture, while the pointer is
                        // still down, and without this it opened the poster options sheet in
                        // the middle of scrolling the rail.
                        _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                        args.Handled = true;
                    }
                }), handledEventsToo: true);

            void EndDrag(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
            {
                if (!isPointerDown)
                    return;
                if (isDragging)
                {
                    _suppressCardTapUntilTick = Environment.TickCount64 + 350;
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

        var cardStep = Math.Round(AnimePosterGrid.ZoomedListCellWidth) + 10d * Settings.PosterGridZoom;
        // Only what the viewport can show (plus a small margin): the rest is appended on scroll.
        var needed = (int)Math.Ceiling((viewportW + 60d) / cardStep);
#if WINDOWS
        // Windows rails are a plain StackLayout (no virtualization): every realised card is
        // re-arranged on each appearance, which at desktop widths meant ~15 cards x all rails
        // and over a second just switching back to Discover. Cap the eager fill; the carousel
        // scroll handlers append the rest as the rail is scrolled.
        needed = Math.Min(needed, 10);
#endif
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
            .Where(v => v.Rail.Id != "continue")
            .OrderBy(v => v.Rail.DisplayOrder)
            .Select(v => v.Root)
            .ToList();
        var targetIndex = orderedRoots.IndexOf(railRoot);
        if (targetIndex < 0 || targetIndex >= RailsHost.Children.Count)
            RailsHost.Children.Add(railRoot);
        else
            RailsHost.Children.Insert(targetIndex, railRoot);
    }
}

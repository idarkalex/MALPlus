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
#if !WINDOWS
    private DataTemplate CreateDiscoverRailCardTemplate() => new(() =>
    {
        var posterCard = new AnimePosterCard
        {
            QuickStepEnabled = false,
            CornerRadius = 10,
            TitleOverlay = true,
            BadgeVisible = true
        };
        posterCard.SetBinding(VisualElement.WidthRequestProperty, nameof(DiscoverRailCardItem.CardWidth));
        posterCard.SetBinding(VisualElement.HeightRequestProperty, nameof(DiscoverRailCardItem.CardHeight));
        posterCard.SetBinding(AnimePosterCard.TargetCardWidthProperty, nameof(DiscoverRailCardItem.CardWidth));
        posterCard.SetBinding(AnimePosterCard.PosterUrlProperty, nameof(DiscoverRailCardItem.PosterUrl));
        posterCard.SetBinding(AnimePosterCard.TitleProperty, nameof(DiscoverRailCardItem.Title));
        posterCard.SetBinding(AnimePosterCard.TypeTagProperty, nameof(DiscoverRailCardItem.TypeTag));
        posterCard.SetBinding(AnimePosterCard.ScoreTagProperty, nameof(DiscoverRailCardItem.ScoreTag));
        posterCard.SetBinding(AnimePosterCard.SeasonTagProperty, nameof(DiscoverRailCardItem.SeasonTag));
        posterCard.SetBinding(AnimePosterCard.BottomAirTagProperty, nameof(DiscoverRailCardItem.BottomAirTag));
        posterCard.SetBinding(AnimePosterCard.BadgeAccentProperty, nameof(DiscoverRailCardItem.BadgeAccent));
        posterCard.SetBinding(AnimePosterCard.BadgeAccentColorProperty, nameof(DiscoverRailCardItem.BadgeAccentColor));
        posterCard.SetBinding(AnimePosterCard.BadgeMainProperty, nameof(DiscoverRailCardItem.BadgeMain));

        posterCard.LongPressed += async (s, _) =>
        {
            if (s is AnimePosterCard c && c.BindingContext is DiscoverRailCardItem cardItem)
                await HandleCardLongPressAsync(cardItem.Item, cardItem.Vm);
        };

        var cardTap = new TapGestureRecognizer();
        cardTap.Tapped += async (s, _) =>
        {
            if (Environment.TickCount64 < _suppressCardTapUntilTick)
                return;
            if (s is AnimePosterCard c && c.BindingContext is DiscoverRailCardItem cardItem)
                await NavigateToDetailsAsync(cardItem.Item);
        };
        posterCard.GestureRecognizers.Add(cardTap);
        return posterCard;
    });

    private List<DiscoverRailCardItem> BuildDiscoverRailItems(IReadOnlyList<DiscoveryItem> items, bool isFromLibrary)
    {
        var cellWidth = Math.Round(AnimePosterGrid.ZoomedListCellWidth);
        var posterHeight = cellWidth / AnimePosterGrid.PosterAspect;
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);
        var list = new List<DiscoverRailCardItem>(items.Count);

        foreach (var item in items)
        {
            var vm = isFromLibrary ? AnimeItemFactory.CreateFromDiscovery(item) : null;
            if (vm != null && (vm.Airing || string.Equals(item.ReasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase) || vm.MyStatus == AnimeStatus.Watching))
                vm.RefreshTimeTillNextAirInBackground();

            var reasonOverride = BuildContinueBadgeTag(item.ReasonBadge);
            var bottomAirTag = reasonOverride
                ?? (!string.IsNullOrWhiteSpace(vm?.BottomAirTag) ? vm.BottomAirTag : null);

            var accentColor = !string.IsNullOrWhiteSpace(vm?.LibraryBadgeAccentColor) &&
                              Color.TryParse(vm.LibraryBadgeAccentColor, out var parsedColor)
                ? parsedColor
                : Colors.White;

            var cardItem = new DiscoverRailCardItem
            {
                Item = item,
                Vm = vm,
                CardWidth = cellWidth,
                CardHeight = cellHeight,
                PosterUrl = ResolveBestPosterUrl(vm, item),
                Title = item.Title ?? string.Empty,
                TypeTag = !string.IsNullOrWhiteSpace(vm?.TypeTag) ? vm.TypeTag : (Settings.ShowFormatTag ? item.Type : null),
                ScoreTag = !string.IsNullOrWhiteSpace(vm?.CardScore)
                    ? vm.CardScore
                    : (Settings.PosterScoreDisplay == 0 && item.Score > 0 ? item.Score.ToString("0.00", CultureInfo.InvariantCulture) : null),
                SeasonTag = vm?.SeasonTag,
                BottomAirTag = bottomAirTag,
                BadgeAccent = vm?.LibraryBadgeAccent,
                BadgeAccentColor = accentColor,
                BadgeMain = vm?.LibraryBadgeMain
            };

            if (vm != null)
            {
                PropertyChangedEventHandler handler = (_, args) =>
                {
                    if (args.PropertyName == nameof(AnimeItemViewModel.BottomAirTag) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccent) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccentColor))
                    {
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            cardItem.BottomAirTag = reasonOverride
                                ?? (!string.IsNullOrWhiteSpace(vm.BottomAirTag) ? vm.BottomAirTag : null);
                            cardItem.BadgeAccent = vm.LibraryBadgeAccent;
                            cardItem.BadgeMain = vm.LibraryBadgeMain;
                            if (!string.IsNullOrWhiteSpace(vm.LibraryBadgeAccentColor) &&
                                Color.TryParse(vm.LibraryBadgeAccentColor, out var updatedColor))
                            {
                                cardItem.BadgeAccentColor = updatedColor;
                            }
                            cardItem.NotifyTagChanged();
                        });
                    }
                };
                vm.PropertyChanged += handler;
                _vmSubscriptions.Add((vm, handler));
            }

            list.Add(cardItem);
        }

        return list;
    }
#endif

    private View BuildAppPosterCard(DiscoveryItem item)
    {
        var cellWidth = Math.Round(AnimePosterGrid.ZoomedListCellWidth);
        var posterHeight = cellWidth / AnimePosterGrid.PosterAspect;
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        var posterCard = new AnimePosterCard
        {
            IsStandalone = true,
            QuickStepEnabled = false,
            CornerRadius = 10,
            WidthRequest = cellWidth,
            HeightRequest = cellHeight,
            TargetCardWidth = cellWidth,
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

        // Continue Watching carries its own priority badge ("EP 12 new", "All watched"); it
        // wins over the generic countdown so the new episode is what the card shouts about.
        var reasonOverride = BuildContinueBadgeTag(item.ReasonBadge);
        var bottomAirTag = reasonOverride
            ?? (!string.IsNullOrWhiteSpace(vm?.BottomAirTag) ? vm.BottomAirTag : null);

        var accentColor = !string.IsNullOrWhiteSpace(vm?.LibraryBadgeAccentColor) &&
                          Color.TryParse(vm.LibraryBadgeAccentColor, out var parsedColor)
            ? parsedColor
            : Colors.White;

        posterCard.BindingContext = vm;
        posterCard.PosterUrl = ResolveBestPosterUrl(vm, item);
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
                    MainThread.BeginInvokeOnMainThread(() => SyncPosterCardFromVm(posterCard, vm, reasonOverride));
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

    private static string BuildContinueBadgeTag(string reasonBadge)
    {
        if (string.IsNullOrWhiteSpace(reasonBadge))
            return null;
        if (string.Equals(reasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase))
            return "● Airing today";
        if (string.Equals(reasonBadge, "All watched", StringComparison.OrdinalIgnoreCase))
            return "● All watched";
        if (reasonBadge.StartsWith("New EP ", StringComparison.Ordinal))
            return "● " + reasonBadge;
        return null;
    }

    private static void SyncPosterCardFromVm(AnimePosterCard card, AnimeItemViewModel vm, string reasonOverride)
    {
        if (card == null || vm == null)
            return;

        card.BottomAirTag = reasonOverride
            ?? (!string.IsNullOrWhiteSpace(vm.BottomAirTag) ? vm.BottomAirTag : null);
        card.BadgeAccent = vm.LibraryBadgeAccent;
        card.BadgeMain = vm.LibraryBadgeMain;
        if (!string.IsNullOrWhiteSpace(vm.LibraryBadgeAccentColor) &&
            Color.TryParse(vm.LibraryBadgeAccentColor, out var accentColor))
        {
            card.BadgeAccentColor = accentColor;
        }
    }

    private static string ResolveBestPosterUrl(AnimeItemViewModel vm, DiscoveryItem item)
    {
        var raw = vm?.ImgUrl;
        if (string.IsNullOrWhiteSpace(raw))
            raw = !string.IsNullOrWhiteSpace(item?.LargeImgUrl) ? item.LargeImgUrl : item?.ImgUrl;
        return !string.IsNullOrWhiteSpace(raw) && raw.Contains("myanimelist.net", StringComparison.OrdinalIgnoreCase)
            ? MalImageUrl.Normalize(raw)
            : raw;
    }
}

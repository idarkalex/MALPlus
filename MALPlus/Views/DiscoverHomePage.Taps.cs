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
    private async Task HandleCardLongPressAsync(DiscoveryItem item, AnimeItemViewModel vm)
    {
        if (item == null)
            return;

        // A long press that lands in the middle of a horizontal drag is not a request for the
        // options sheet: the rail is being scrolled.
        if (Environment.TickCount64 < _suppressCardTapUntilTick)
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
            var previewImg = !string.IsNullOrWhiteSpace(item.LargeImgUrl) ? item.LargeImgUrl : item.ImgUrl;
            var args = new AnimeDetailsPageNavigationArgs(
                item.Id,
                item.Title ?? string.Empty,
                null,
                null,
                null)
            {
                AnimeMode = !item.IsManga,
                Source = PageIndex.PageDiscover,
                PreviewImageUrl = previewImg,
                PreviewBannerUrl = item.BannerUrl
            };

            var qs = item.IsManga ? "&manga=true" : "";
            await MauiDetailsNavigationHandoff.NavigateAsync(
                $"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? string.Empty)}{qs}",
                args);
        }
        catch
        {
        }
    }

    // ── Tap Handlers ─────────────────────────────────────────────────────────

    private async void OnHeroTapped(object sender, EventArgs e)
    {
        await NavigateToDetailsAsync(_dailyPickItem);
    }

    private async void OnSearchTapped(object sender, EventArgs e)
    {
        try { await Shell.Current.GoToAsync("search"); } catch { }
    }

    private async void OnUpcomingAllTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        try { await Shell.Current.GoToAsync("calendar?mode=global"); } catch { }
    }

    private async void OnUpcomingMineTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        try { await Shell.Current.GoToAsync("calendar?mode=mine"); } catch { }
    }

    private async void OnRandomAnimeTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await JumpToRandomAsync(false);
    }

    private async void OnRandomMangaTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await JumpToRandomAsync(true);
    }

    private async void OnRandomFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        var picked = await OptionsSheetHost.PickAsync("Random Roulette Filters", null, new[]
        {
            new OptionsSheetItem("Anime filters", "icon_anime"),
            new OptionsSheetItem("Manga filters", "icon_search")
        });
        if (picked == "Anime filters")
            await RandomDiscoveryService.EditFilterAsync(false);
        else if (picked == "Manga filters")
            await RandomDiscoveryService.EditFilterAsync(true);
    }

    private async void OnRandomAnimeFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await RandomDiscoveryService.EditFilterAsync(false);
    }

    private async void OnRandomMangaFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await RandomDiscoveryService.EditFilterAsync(true);
    }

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
            await MauiDetailsNavigationHandoff.NavigateAsync(
                $"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? "")}{qs}");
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
        if (_toolBusy || Environment.TickCount64 < _suppressCardTapUntilTick)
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
        if (_toolBusy || Environment.TickCount64 < _suppressCardTapUntilTick)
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

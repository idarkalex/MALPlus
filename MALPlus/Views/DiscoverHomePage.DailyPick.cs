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
    private void ResetHeroUi()
    {
        HeroTitleLabel.Text = string.Empty;
        HeroPickLabel.Text = "Today's Pick";
        HeroScoreChip.IsVisible = false;
        HeroTypeChip.IsVisible = false;
        HeroSeasonChip.IsVisible = false;
        HeroEpsChip.IsVisible = false;
        HeroSynopsisLabel.IsVisible = false;

        HeroBannerImage.ImageUrl = null;
        HeroBannerImage.Opacity = 0;
        HeroBannerImage.IsVisible = true;
        HeroBannerImage.FocalX = 0.5f;
        HeroBannerImage.FocalY = 0.35f;

        HeroBlurView.IsVisible = true;
        HeroBlurView.ImageUrl = null;
    }

    // Shows a resolved banner in the focal-crop banner view and kicks off
    // smart-crop focal resolution. A cached focal point is applied before
    // the URL is set so repeat views do not jump; a fresh computation lands
    // once the image bytes are available (usually while still decoding).
    private bool ApplyHeroBanner(string url, int malId, bool isManga)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (HeroSmartCrop.TryGetCached(malId, isManga, out var fx, out var fy))
        {
            HeroBannerImage.FocalX = fx;
            HeroBannerImage.FocalY = fy;
        }

        HeroBannerImage.ImageUrl = url;
        HeroBannerImage.IsVisible = true;
        HeroBannerImage.Opacity = 1;
        _ = ApplyHeroFocalAsync(url, malId, isManga);
        return true;
    }

    private async Task ApplyHeroFocalAsync(string url, int malId, bool isManga)
    {
        try
        {
            var aspect = (HeroGrid.Width > 0 ? HeroGrid.Width : 412d) / 245d;
            var focal = await HeroSmartCrop.ResolveAsync(
                url, malId, isManga, aspect, _loadCts?.Token ?? CancellationToken.None)
                .ConfigureAwait(false);
            if (focal == null)
                return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_dailyPickItem == null || _dailyPickItem.Id != malId)
                    return;
                HeroBannerImage.FocalX = focal.Value.X;
                HeroBannerImage.FocalY = focal.Value.Y;
            });
        }
        catch { }
    }

    private void RenderDailyPick(DiscoveryItem item)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { RenderDailyPickCore(item); }
        finally
        {
            if (sw.ElapsedMilliseconds > 120)
                MALPlus.Services.AppLog.Warn("Perf", $"discover-pick {sw.ElapsedMilliseconds}ms badge={item?.ReasonBadge}");
        }
    }

    private void RenderDailyPickCore(DiscoveryItem item)
    {
        if (item == null)
            return;

        _dailyPickItem = item;
#if DEBUG
        RecordSmokeEvent($"pick:{item.ReasonBadge ?? "?"}");
#endif

        if (!string.IsNullOrWhiteSpace(item.BannerUrl) &&
            ApplyHeroBanner(item.BannerUrl, item.Id, item.IsManga))
        {
#if DEBUG
            RecordSmokeEvent("banner");
#endif
        }
        else
        {
            // BlurHeroView acts as backdrop until the horizontal banner fades in over it
            var posterUrl = !string.IsNullOrWhiteSpace(item.LargeImgUrl) ? item.LargeImgUrl : item.ImgUrl;
            HeroBlurView.ImageUrl = posterUrl;
            HeroBlurView.IsVisible = true;
            HeroBannerImage.Opacity = 0;
            HeroBannerImage.IsVisible = true;

            // Resolve horizontal banner ASAP (disk cache -> direct AniList -> Kitsu)
            var malId = item.Id;
            var isManga = item.IsManga;
            var ct = _loadCts?.Token ?? CancellationToken.None;
            _ = Task.Run(async () =>
            {
                var bannerUrl = await AniListAiringQuery.GetBannerImageUrlAsync(malId, isManga, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(bannerUrl) || ct.IsCancellationRequested)
                {
#if DEBUG
                    RecordSmokeEvent("bannerMiss");
#endif
                    return;
                }

                item.BannerUrl = bannerUrl;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_dailyPickItem == null || _dailyPickItem.Id != malId)
                        return;

                    if (!ApplyHeroBanner(bannerUrl, malId, isManga))
                        return;
#if DEBUG
                    RecordSmokeEvent("banner");
#endif
                });
            }, ct);
        }

        // 1. Title
        HeroTitleLabel.Text = item.Title ?? string.Empty;

        // 2. Section header above the title, then Score > Type > Season > Episodes chips
        HeroPickLabel.Text = "Today's Pick";

        if (item.Score > 0)
        {
            HeroScoreChip.Text = $"★ {item.Score:0.00}";
            HeroScoreChip.IsVisible = true;
        }
        else
        {
            HeroScoreChip.IsVisible = false;
        }

        if (!string.IsNullOrWhiteSpace(item.Type))
        {
            HeroTypeChip.Text = item.Type.ToUpperInvariant();
            HeroTypeChip.IsVisible = true;
        }
        else
        {
            HeroTypeChip.IsVisible = false;
        }

        var seasonText = BuildSeasonLabel(item);
        if (!string.IsNullOrWhiteSpace(seasonText))
        {
            HeroSeasonChip.Text = seasonText.ToUpperInvariant();
            HeroSeasonChip.IsVisible = true;
        }
        else
        {
            HeroSeasonChip.IsVisible = false;
        }

        if (item.AllEpisodes > 0 && !string.Equals(item.Type, "Movie", StringComparison.OrdinalIgnoreCase))
        {
            HeroEpsChip.Text = item.AllEpisodes == 1 ? "1 EP" : $"{item.AllEpisodes} EPS";
            HeroEpsChip.IsVisible = true;
        }
        else
        {
            HeroEpsChip.IsVisible = false;
        }

        // 3. Synopsis (2 lines)
        if (!string.IsNullOrWhiteSpace(item.Synopsis))
        {
            HeroSynopsisLabel.Text = item.Synopsis;
            HeroSynopsisLabel.IsVisible = true;
        }
        else
        {
            HeroSynopsisLabel.IsVisible = false;
        }
    }

    private static string BuildSeasonLabel(DiscoveryItem item)
    {
        if (item.Year <= 0)
            return string.Empty;

        // Try to derive a season from AirStartDate month
        if (!string.IsNullOrWhiteSpace(item.AirStartDate) &&
            DateTime.TryParse(item.AirStartDate, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var dt))
        {
            var season = dt.Month switch
            {
                1 or 2 or 3   => "Winter",
                4 or 5 or 6   => "Spring",
                7 or 8 or 9   => "Summer",
                _             => "Fall"
            };
            return $"{season} {item.Year}";
        }
        return item.Year.ToString(CultureInfo.InvariantCulture);
    }

    private void RenderDailyGem(DiscoveryItem item)
    {
        if (item == null)
            return;
        _dailyGemItem = item;
#if DEBUG
        RecordSmokeEvent("gem");
#endif
        // Gem is used only for the Rising rail fold-in on mobile; no separate card in new layout.
        SyncGemPresentation();
    }

    private bool GemFoldsIntoRail => _dailyGemItem != null;

    private HomeRail WithGemFirst(HomeRail rail)
    {
        if (rail == null || rail.Id != "rising" || !GemFoldsIntoRail)
            return rail;
        if (rail.Items.Any(i => i.Id == _dailyGemItem.Id))
            return rail;

        var items = new List<DiscoveryItem>(rail.Items.Count + 1) { _dailyGemItem };
        items.AddRange(rail.Items);
        return new HomeRail
        {
            Id = rail.Id,
            Title = rail.Title,
            Subtitle = rail.Subtitle,
            AccentHex = rail.AccentHex,
            DisplayOrder = rail.DisplayOrder,
            IsFromLibrary = rail.IsFromLibrary,
            Items = items
        };
    }

    private void SyncGemPresentation()
    {
        // In the new layout the gem folds into the Rising rail (mobile-only folding).
        if (_rawRisingRail != null && _dailyGemItem != null && _railViews.ContainsKey("rising"))
            ApplyRail(WithGemFirst(_rawRisingRail));

        // Last resort for the hero: if the feed never emitted a pick (locked
        // pick absent from today's candidates, cold-start library race),
        // show the first already-applied rail item instead of an empty hero.
        // RenderDailyPick does not record locks — recording happens in the
        // discovery service — so this never overwrites today's locked pick;
        // a definitive emit on a later load replaces it.
        if (_dailyPickItem == null)
        {
            foreach (var railId in new[] { "trending", "foryou", "rising" })
            {
                if (_railViews.TryGetValue(railId, out var state) &&
                    state.Rail?.Items != null && state.Rail.Items.Count > 0)
                {
                    RenderDailyPick(state.Rail.Items[0]);
                    break;
                }
            }
        }
    }

    // ── Rails ───────────────────────────────────────────────────────────────

    private void EnqueueRail(HomeRail rail)
    {
        if (rail == null || rail.Items == null || rail.Items.Count == 0)
            return;

        if (rail.Id == "rising")
        {
            _rawRisingRail = rail;
            if (GemFoldsIntoRail)
                rail = WithGemFirst(rail);
        }

        // Every rail goes through the queue (one per UI turn): applying the
        // first rails synchronously during feed load blocked the UI thread
        // for ~1s, during which Shell kept showing the previous page.
        _pendingRailQueue.Enqueue(rail);
        if (_drainingRailQueue)
            return;

        _drainingRailQueue = true;
        MainThread.BeginInvokeOnMainThread(DrainNextQueuedRail);
    }

    private void DrainNextQueuedRail()
    {
        if (_pendingRailQueue.Count == 0)
        {
            _drainingRailQueue = false;
            SyncGemPresentation();
            InitializationRoutines.MarkPrimaryTabReady();
            return;
        }

        // Batch 1 below-the-fold rail per UI turn so each frame stays responsive.
        if (_pendingRailQueue.Count > 0)
            ApplyRail(_pendingRailQueue.Dequeue());

        if (_pendingRailQueue.Count > 0)
            MainThread.BeginInvokeOnMainThread(DrainNextQueuedRail);
        else
        {
            _drainingRailQueue = false;
            SyncGemPresentation();
            InitializationRoutines.MarkPrimaryTabReady();
        }
    }
}

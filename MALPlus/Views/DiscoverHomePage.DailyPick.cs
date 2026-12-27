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
        _heroPainted = false;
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

    private double ComputeHeroAspect()
    {
        var w = HeroGrid?.Width > 0 ? HeroGrid.Width : (DeviceDisplay.Current.MainDisplayInfo.Width / Math.Max(1d, DeviceDisplay.Current.MainDisplayInfo.Density));
        if (w <= 0) w = 412d;
        var h = HeroBaseHeight + GetTopInsetDp();
        return w / Math.Max(120d, h);
    }

    // Atomically prepares banner bytes, focal crop, and decoded bitmap BEFORE
    // committing to HeroBannerView so the hero paints once at its final position.
    private void StartAtomicHeroBannerLoad(string url, int malId, bool isManga, string fallbackPosterUrl)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        var aspect = ComputeHeroAspect();
        var ct = _loadCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            var ok = await HeroBannerImage.LoadAndCommitAsync(url, malId, isManga, aspect, ct).ConfigureAwait(false);
            if (!ok && !ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(fallbackPosterUrl))
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_dailyPickItem == null || _dailyPickItem.Id != malId)
                        return;
                    HeroBlurView.ImageUrl = fallbackPosterUrl;
                    HeroBlurView.IsVisible = true;
                    _heroPainted = true;
                    TryMarkDiscoverReady();
                });
            }
#if DEBUG
            if (ok) RecordSmokeEvent("banner");
#endif
        }, ct);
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

        // Do not flip an already-rendered pick mid-session unless forceRefresh cleared _dailyPickItem.
        if (_dailyPickItem != null && _dailyPickItem.Id != item.Id && _heroPainted)
            return;

        _dailyPickItem = item;
        StartupTrace.TryMarkOnce("discover-pick-bound");
#if DEBUG
        RecordSmokeEvent($"pick:{item.ReasonBadge ?? "?"}");
#endif

        var posterUrl = !string.IsNullOrWhiteSpace(item.LargeImgUrl) ? item.LargeImgUrl : item.ImgUrl;
        if (!string.IsNullOrWhiteSpace(item.BannerUrl))
        {
            // Keep BlurHeroView idle when a banner URL is already known (avoids baking
            // a 900px CPU Gaussian blur just to cover a few milliseconds of decode).
            StartAtomicHeroBannerLoad(item.BannerUrl, item.Id, item.IsManga, posterUrl);
        }
        else
        {
            // Try resolving the horizontal banner URL quickly BEFORE falling back to BlurHeroView,
            // avoiding the blank -> blur -> banner -> recrop sequence.
            var malId = item.Id;
            var isManga = item.IsManga;
            var ct = _loadCts?.Token ?? CancellationToken.None;
            _ = Task.Run(async () =>
            {
                string bannerUrl = null;
                try
                {
                    using var bannerTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    bannerTimeout.CancelAfter(2000);
                    bannerUrl = await AniListAiringQuery.GetBannerImageUrlAsync(malId, isManga, bannerTimeout.Token).ConfigureAwait(false);
                }
                catch { }

                if (ct.IsCancellationRequested)
                    return;

                if (string.IsNullOrWhiteSpace(bannerUrl))
                {
#if DEBUG
                    RecordSmokeEvent("bannerMiss");
#endif
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        if (_dailyPickItem == null || _dailyPickItem.Id != malId)
                            return;
                        HeroBlurView.ImageUrl = posterUrl;
                        HeroBlurView.IsVisible = true;
                        HeroBannerImage.Opacity = 0;
                        _heroPainted = true;
                        TryMarkDiscoverReady();
                    });
                    return;
                }

                item.BannerUrl = bannerUrl;
                StartAtomicHeroBannerLoad(bannerUrl, malId, isManga, posterUrl);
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
            HeroTypeChip.Text = item.Type;
            HeroTypeChip.IsVisible = true;
        }
        else
        {
            HeroTypeChip.IsVisible = false;
        }

        var seasonText = BuildSeasonLabel(item);
        if (!string.IsNullOrWhiteSpace(seasonText))
        {
            HeroSeasonChip.Text = seasonText;
            HeroSeasonChip.IsVisible = true;
        }
        else
        {
            HeroSeasonChip.IsVisible = false;
        }

        if (item.AllEpisodes > 0 && !string.Equals(item.Type, "Movie", StringComparison.OrdinalIgnoreCase))
        {
            HeroEpsChip.Text = item.AllEpisodes == 1 ? "1 ep" : $"{item.AllEpisodes} eps";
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

        TryMarkDiscoverReady();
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
            TryMarkDiscoverReady();
            return;
        }

        // Batch visible above-the-fold rails while the splash is still up so
        // Discover is completely mounted before releasing the splash.
        var duringSplash = !InitializationRoutines.PrimaryTabReady.Task.IsCompleted;
        if (duringSplash)
        {
            while (_pendingRailQueue.Count > 0)
            {
                var next = _pendingRailQueue.Dequeue();
                ApplyRail(next);
                if (next?.Id != "continue" && next?.Id != "foryou" && next?.Id != "rising")
                    break;
            }
        }
        else
        {
            ApplyRail(_pendingRailQueue.Dequeue());
        }

        if (_pendingRailQueue.Count > 0)
            MainThread.BeginInvokeOnMainThread(DrainNextQueuedRail);
        else
        {
            _drainingRailQueue = false;
            SyncGemPresentation();
            TryMarkDiscoverReady();
        }
    }
}

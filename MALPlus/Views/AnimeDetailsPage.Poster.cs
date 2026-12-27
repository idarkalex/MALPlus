using System;
using MALPlus.Services;
using MALPlus.XShared.ViewModels.Details;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    // Poster width/height ratio, decoded from the cached cover. F (top-anchored) and G (zoom to the
    // sides) need it to size the poster exactly; defaults to 2:3 until the cover is available.
    private double _posterAspect = 2d / 3d;
    private string _posterAspectUrl;

    /// <summary>
    ///     Sets the poster size and aspect for the chosen variant. A keeps the original 340x380;
    ///     B fills the whole hero (cropped); C is medium; D is small and E is a mini poster. F is a
    ///     big poster anchored to the top (the hero crops the bottom) and G fits the whole poster at
    ///     hero height so the collapse zoom grows it until it fills the width. The hero stays 460 dp.
    /// </summary>
    private void ApplyHeroPosterSize(HeroLayoutVariant variant)
    {
        if (PosterContainer == null)
            return;

        var heroWidth = PageScroll?.Width > 0
            ? PageScroll.Width
            : Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Width /
              Math.Max(1, Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density);
        var aspect = _posterAspect > 0 ? _posterAspect : 2d / 3d;

        double width;
        double height;
        Aspect imageAspect;

        switch (variant)
        {
            case HeroLayoutVariant.TopBanner:
                // The container is the poster's natural height at full width and is pinned to the
                // top, so the hero (460) shows the top of the poster and crops the bottom.
                width = heroWidth;
                height = heroWidth / aspect;
                imageAspect = Aspect.AspectFill;
                break;
            case HeroLayoutVariant.Compact:
                // HeroCompactContent is laid out in reference coordinates (393 dp wide) and
                // scaled as a unit by ApplyCompactHeroScale, so everything here is in those
                // reference units: the poster takes 30% of the reference width and can never
                // spill into the title/actions column because the whole block scales together.
                ApplyCompactHeroScale();
                if (HeroCompactPosterContainer != null)
                {
                    var compactW = Math.Round(CompactHeroRefWidth * 0.30);
                    var maxPosterH = CompactHeroRefHeight - CompactHeroPaddingV;
                    var compactH = Math.Round(compactW / aspect);
                    if (compactH > maxPosterH)
                    {
                        compactH = maxPosterH;
                        compactW = Math.Round(compactH * aspect);
                    }

                    if (HeroCompactContent != null && HeroCompactContent.ColumnDefinitions.Count > 0)
                    {
                        HeroCompactContent.ColumnDefinitions[0].Width = new GridLength(compactW, GridUnitType.Absolute);
                        HeroCompactContent.ColumnSpacing = 12;
                    }

                    // The right column (title + chips + status/actions) and the poster share
                    // the same vertical bounds: inner height = tallest of both, so nothing
                    // sticks out above the poster top or below its bottom. The hero height
                    // follows that instead of staying at a fixed 218 dp.
                    var rightWidth = Math.Max(60, CompactHeroRefWidth - CompactHeroPaddingLeftRight - 12 - compactW);
                    var rightH = MeasureCompactRightHeight(rightWidth);
                    var innerH = Math.Clamp(Math.Round(Math.Max(compactH, rightH)), 120, 260);
                    var nextRefHeight = innerH + CompactHeroPaddingV;
                    if (Math.Abs(_compactHeroRefHeight - nextRefHeight) > 0.01)
                    {
                        _compactHeroRefHeight = nextRefHeight;

                        HeroCompactPosterContainer.WidthRequest = compactW;
                        HeroCompactPosterContainer.HeightRequest = innerH;
                        HeroCompactPosterContainer.MaximumWidthRequest = compactW;
                        HeroCompactPosterContainer.VerticalOptions = LayoutOptions.Fill;
                        if (HeroCompactPosterContainer.Content is Image compactImg)
                        {
                            compactImg.WidthRequest = compactW;
                            compactImg.HeightRequest = innerH;
                            compactImg.Aspect = Aspect.AspectFill;
                            compactImg.HorizontalOptions = LayoutOptions.Fill;
                            compactImg.VerticalOptions = LayoutOptions.Fill;
                        }

                        ApplyCompactHeroScale();
                        ApplyCompactHeroHeight();
                    }
                }
                return;
            default: // FramedPoster
                // Fit the entire poster inside the frame so tall covers are never cropped at the bottom.
                height = 400;
                width = Math.Min(360, height * aspect);
                imageAspect = Aspect.AspectFit;
                break;
        }

        PosterContainer.WidthRequest = width;
        PosterContainer.HeightRequest = height;

        // TopBanner is top-anchored; FramedPoster is centered.
        PosterContainer.VerticalOptions = variant == HeroLayoutVariant.TopBanner
            ? LayoutOptions.Start
            : LayoutOptions.Center;

        if (PosterContainer.Content is Image posterImage)
        {
            posterImage.Aspect = imageAspect;
            posterImage.HeightRequest = double.NaN;
            posterImage.VerticalOptions = variant == HeroLayoutVariant.TopBanner
                ? LayoutOptions.Start
                : LayoutOptions.Center;
        }
    }

    /// <summary>
    ///     Decodes the cached cover to learn its aspect ratio and re-sizes the poster when it changes.
    ///     The cover may not be cached yet on first open, so this also runs from ImageDownloaded.
    /// </summary>
    private void RefreshPosterAspect()
    {
        var url = CleanPosterUrl((BindingContext as AnimeDetailsPageViewModel)?.DetailImage);
        if (string.IsNullOrEmpty(url))
            return;
        if (url != _posterAspectUrl)
        {
            _posterAspectUrl = url;
            _posterAspect = 2d / 3d;
        }
        TryApplyPosterAspect(url);
    }

    private void OnPosterImageDownloaded(string url)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var cleaned = CleanPosterUrl(url);
            var current = CleanPosterUrl((BindingContext as AnimeDetailsPageViewModel)?.DetailImage);
            if (!string.IsNullOrEmpty(current) && cleaned == current)
            {
                _posterAspectUrl = current;
                TryApplyPosterAspect(current);
            }
        });
    }

    private static string CleanPosterUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return url;
        var idx = url.IndexOf("#_r=", StringComparison.Ordinal);
        return idx >= 0 ? url.Substring(0, idx) : url;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _posterAspectCache =
        new(StringComparer.Ordinal);

    private void TryApplyPosterAspect(string url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        if (_posterAspectCache.TryGetValue(url, out var cachedAspect) && cachedAspect > 0)
        {
            ApplyAspectIfChanged(cachedAspect);
            return;
        }

        var cached = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
        if (string.IsNullOrEmpty(cached))
            return;

        _ = Task.Run(() =>
        {
            try
            {
                using var stream = System.IO.File.OpenRead(cached);
                using var codec = SkiaSharp.SKCodec.Create(stream);
                if (codec == null)
                    return;
                var info = codec.Info;
                if (info.Width <= 0 || info.Height <= 0)
                    return;
                var aspect = (double)info.Width / info.Height;
                _posterAspectCache[url] = aspect;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_posterAspectUrl == url)
                        ApplyAspectIfChanged(aspect);
                });
            }
            catch
            {
                // Keep the previous aspect.
            }
        });
    }

    private void ApplyAspectIfChanged(double aspect)
    {
        if (Math.Abs(aspect - _posterAspect) <= 0.01)
        {
            // Width may have been unknown at first layout; sizing again is cheap and fixes F.
            ApplyHeroPosterSize(HeroLayout.Current);
            return;
        }
        _posterAspect = aspect;
        ApplyHeroPosterSize(HeroLayout.Current);
        _lastHeroProgress = double.NaN;
        ApplyHeroState(PageScroll?.ScrollY ?? 0);
    }
}

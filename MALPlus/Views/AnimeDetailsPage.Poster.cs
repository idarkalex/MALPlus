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
                if (HeroCompactPosterContainer != null)
                {
                    var targetH = Math.Max(180, CompactHeroExpandedHeight - 22);
                    var compactW = Math.Clamp(targetH * aspect, 118, 145);
                    HeroCompactPosterContainer.WidthRequest = compactW;
                    HeroCompactPosterContainer.HeightRequest = -1;
                }
                return;
            default: // FramedPoster
                // Fit the entire poster inside the frame so tall covers are never cropped at the bottom.
                height = 380;
                width = Math.Min(340, height * aspect);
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

    private void TryApplyPosterAspect(string url)
    {
        var cached = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
        if (string.IsNullOrEmpty(cached))
            return;
        try
        {
            using var bmp = SkiaSharp.SKBitmap.Decode(cached);
            if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                return;
            var aspect = (double)bmp.Width / bmp.Height;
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
        catch
        {
            // Keep the previous aspect.
        }
    }
}

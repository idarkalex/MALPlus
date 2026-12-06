using MALPlus.XShared.Utils;

namespace MALPlus.Services;

/// <summary>
///     The header variants the anime/manga details page can show.
/// </summary>
/// <remarks>
///     FramedPoster (1) shows the full poster framed over the blurred background.
///     TopBanner (6) is a full-width poster anchored to the top (the bottom is cropped).
///     Compact (8) puts a smaller full poster on the left with the title, chips, and actions on the right.
/// </remarks>
public enum HeroLayoutVariant
{
    FramedPoster = 1,
    TopBanner = 6,
    Compact = 8
}

/// <summary>
///     Reads the chosen header layout.
/// </summary>
public static class HeroLayout
{
    public static HeroLayoutVariant Current
    {
        get
        {
            var value = Settings.HeroLayout;
            return value switch
            {
                (int)HeroLayoutVariant.FramedPoster => HeroLayoutVariant.FramedPoster,
                (int)HeroLayoutVariant.Compact => HeroLayoutVariant.Compact,
                _ => HeroLayoutVariant.TopBanner
            };
        }
    }

    public static bool Enabled => true;

    /// <summary>
    ///     All active hero variants draw behind the status bar (the hero bleeds up to the top edge).
    /// </summary>
    public static bool BleedsUnderStatusBar => true;
}
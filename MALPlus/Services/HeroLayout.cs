using MALPlus.XShared.Utils;

namespace MALPlus.Services;

/// <summary>
///     The header variants the anime/manga details page can show.
/// </summary>
/// <remarks>
///     Classic is the layout the app has always had. A, B and C are the redesign attempts; they
///     differ only in where the status row and the progress line sit, so the poster hero itself is
///     the same in all of them. D, E and F are the action-row trials: they reuse B's hero whole and
///     only swap the status/score/favourite/progress row (segmented bar, separate pills, two rows)
///     and the trailer glyph, so the three can be compared on the device without a rebuild. G is
///     C's hero with the edge-to-edge treatment and a larger action row.
/// </remarks>
public enum HeroLayoutVariant
{
    Classic = 0,
    A = 1,
    B = 2,
    C = 3,
    D = 4,
    E = 5,
    F = 6,
    G = 7
}

/// <summary>
///     Reads the chosen header layout.
/// </summary>
/// <remarks>
///     The setting is the switch: Classic puts the old hero back without a rebuild, which is the
///     whole point of keeping both in the same page.
/// </remarks>
public static class HeroLayout
{
    public static HeroLayoutVariant Current
    {
        get
        {
            var value = Settings.HeroLayout;
            return value >= (int)HeroLayoutVariant.A && value <= (int)HeroLayoutVariant.G
                ? (HeroLayoutVariant)value
                : HeroLayoutVariant.Classic;
        }
    }

    public static bool Enabled => Current != HeroLayoutVariant.Classic;

    /// <summary>
    ///     B and its action-row trials share the same hero block, so they also share the
    ///     edge-to-edge treatment that paints the poster behind the status bar. G is C's hero with
    ///     the same treatment. A, C and Classic keep the old inset.
    /// </summary>
    public static bool BleedsUnderStatusBar =>
        Current is HeroLayoutVariant.B or HeroLayoutVariant.D
            or HeroLayoutVariant.E or HeroLayoutVariant.F
            or HeroLayoutVariant.G;
}
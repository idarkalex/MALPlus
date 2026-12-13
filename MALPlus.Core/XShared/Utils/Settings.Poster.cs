using System;
using System.Collections.Generic;
using System.Linq;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Comm;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.XShared.Utils
{
    public static partial class Settings
    {
        public static event Action PosterGridSpacingChanged;

        public static int PosterGridSpacingDp
        {
            get
            {
                var raw = ApplicationDataService[nameof(PosterGridSpacingDp)];
                if (raw is int intVal)
                    return Math.Clamp(intVal, 0, 24);
                if (raw != null && int.TryParse(raw.ToString(), out var parsed))
                    return Math.Clamp(parsed, 0, 24);

                return (ApplicationDataService[nameof(PosterGridSpacing)] as bool?) ?? true ? 8 : 0;
            }
            set
            {
                var clamped = Math.Clamp(value, 0, 24);
                if (PosterGridSpacingDp == clamped)
                    return;

                ApplicationDataService[nameof(PosterGridSpacingDp)] = clamped;
                ApplicationDataService[nameof(PosterGridSpacing)] = clamped > 0;
                try
                {
                    PosterGridSpacingChanged?.Invoke();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Settings] PosterGridSpacingChanged error: {ex.Message}");
                }
            }
        }

        public static bool PosterGridSpacing
        {
            get => PosterGridSpacingDp > 0;
            set => PosterGridSpacingDp = value ? 8 : 0;
        }

        public static event Action PosterGridZoomChanged;

        /// <summary>
        ///     Poster size multiplier for library grids (1.0 = default). Adjusted
        ///     with Ctrl+wheel / Ctrl+Plus/Minus on desktop and from Settings
        ///     everywhere. Stored through the typed service format ("14:x"), so
        ///     the getter unwraps that prefix (the service parses it back to a
        ///     raw string, not a double).
        /// </summary>
        public static double PosterGridZoom
        {
            get
            {
                try
                {
                    var raw = ApplicationDataService[nameof(PosterGridZoom)]?.ToString();
                    if (!string.IsNullOrEmpty(raw))
                    {
                        if (raw.StartsWith("14:", StringComparison.Ordinal))
                            raw = raw.Substring(3);
                        // The storage service concatenates with the current culture,
                        // so on es-ES the value lands as "1,25": normalize first.
                        raw = raw.Replace(',', '.');
                        if (double.TryParse(raw, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                            return Math.Clamp(parsed, 0.75, 1.5);
                    }
                }
                catch { }
                return 1.0;
            }
            set
            {
                // Deliberately bounded: 75%..150% keeps posters in the usable
                // size band (108..216dp target on desktop) instead of tiny
                // thumbnails or screen-filling crops.
                var clamped = Math.Clamp(value, 0.75, 1.5);
                if (Math.Abs(PosterGridZoom - clamped) < 0.001)
                    return;

                ApplicationDataService[nameof(PosterGridZoom)] = clamped;
                try
                {
                    PosterGridZoomChanged?.Invoke();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Settings] PosterGridZoomChanged error: {ex.Message}");
                }
            }
        }

        public static event Action RoundedPostersChanged;

        public static bool RoundedPosters
        {
            get => (bool)(ApplicationDataService[nameof(RoundedPosters)] ?? true);
            set
            {
                var current = (bool)(ApplicationDataService[nameof(RoundedPosters)] ?? true);
                if (current != value)
                {
                    ApplicationDataService[nameof(RoundedPosters)] = value;
                    try
                    {
                        RoundedPostersChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] RoundedPostersChanged error: {ex.Message}");
                    }
                }
            }
        }

        public static event Action PosterTitleBelowChanged;

        public static bool PosterTitleBelow
        {
            get => (bool)(ApplicationDataService[nameof(PosterTitleBelow)] ?? true);
            set
            {
                var current = (bool)(ApplicationDataService[nameof(PosterTitleBelow)] ?? true);
                if (current != value)
                {
                    ApplicationDataService[nameof(PosterTitleBelow)] = value;
                    try
                    {
                        PosterTitleBelowChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] PosterTitleBelowChanged error: {ex.Message}");
                    }
                }
            }
        }

        public static event Action ShowPosterProgressBarChanged;

        public static bool ShowPosterProgressBar
        {
            get => (bool)(ApplicationDataService[nameof(ShowPosterProgressBar)] ?? true);
            set
            {
                var current = (bool)(ApplicationDataService[nameof(ShowPosterProgressBar)] ?? true);
                if (current != value)
                {
                    ApplicationDataService[nameof(ShowPosterProgressBar)] = value;
                    try
                    {
                        ShowPosterProgressBarChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] ShowPosterProgressBarChanged error: {ex.Message}");
                    }
                }
            }
        }

        public static event Action PosterQuickStepModeChanged;

        /// <summary>
        ///     0 = Off, 1 = + large only, 2 = + large / - small, 3 = + and - equal size.
        /// </summary>
        public static int PosterQuickStepMode
        {
            get => (int)(ApplicationDataService[nameof(PosterQuickStepMode)] ?? 1);
            set
            {
                var clamped = Math.Clamp(value, 0, 3);
                var current = (int)(ApplicationDataService[nameof(PosterQuickStepMode)] ?? 1);
                if (current != clamped)
                {
                    ApplicationDataService[nameof(PosterQuickStepMode)] = clamped;
                    try
                    {
                        PosterQuickStepModeChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] PosterQuickStepModeChanged error: {ex.Message}");
                    }
                }
            }
        }

        public static event Action PosterListLayoutModeChanged;

        /// <summary>
        ///     0 = Poster Grid (default), 1 = Detailed List (Anime/Manga library
        ///     lists only). Values 2-4 from the retired test variants in existing
        ///     installs normalize to 1 on read.
        /// </summary>
        public static int PosterListLayoutMode
        {
            get
            {
                try
                {
                    var raw = ApplicationDataService[nameof(PosterListLayoutMode)] ?? 0;
                    return Convert.ToInt32(raw) >= 1 ? 1 : 0;
                }
                catch
                {
                    return 0;
                }
            }
            set
            {
                var clamped = Math.Clamp(value, 0, 1);
                var current = (int)(ApplicationDataService[nameof(PosterListLayoutMode)] ?? 0);
                if (current != clamped)
                {
                    ApplicationDataService[nameof(PosterListLayoutMode)] = clamped;
                    try
                    {
                        PosterListLayoutModeChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] PosterListLayoutModeChanged error: {ex.Message}");
                    }
                }
            }
        }

        public static event Action GridColumnsChanged;

        public static int GridColumns
        {
            get => (int)(ApplicationDataService[nameof(GridColumns)] ?? 0);
            set
            {
                var current = (int)(ApplicationDataService[nameof(GridColumns)] ?? 0);
                if (current != value)
                {
                    ApplicationDataService[nameof(GridColumns)] = value;
                    try
                    {
                        GridColumnsChanged?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Settings] GridColumnsChanged error: {ex.Message}");
                    }
                }
            }
        }
    }
}

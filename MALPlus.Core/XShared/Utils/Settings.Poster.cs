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
        ///     0 = Poster Grid (default), 1 = Detailed List (Anime/Manga library lists only).
        /// </summary>
        public static int PosterListLayoutMode
        {
            get => (int)(ApplicationDataService[nameof(PosterListLayoutMode)] ?? 0);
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

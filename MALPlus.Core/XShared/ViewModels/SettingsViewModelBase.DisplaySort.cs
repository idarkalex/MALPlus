using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Utils;
using Settings = MALPlus.XShared.Utils.Settings;

namespace MALPlus.XShared.ViewModels
{
    public abstract partial class SettingsViewModelBase
    {
        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForWatching
        {
            get => DisplayModes[(int)Settings.WatchingDisplayMode];
            set => Settings.WatchingDisplayMode = value.Item1;
        }

        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForCompleted
        {
            get => DisplayModes[(int)Settings.CompletedDisplayMode];
            set => Settings.CompletedDisplayMode = value.Item1;
        }

        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForOnHold
        {
            get => DisplayModes[(int)Settings.OnHoldDisplayMode];
            set => Settings.OnHoldDisplayMode = value.Item1;
        }

        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForDropped
        {
            get => DisplayModes[(int)Settings.DroppedDisplayMode];
            set => Settings.DroppedDisplayMode = value.Item1;
        }

        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForPlanned
        {
            get => DisplayModes[(int)Settings.PlannedDisplayMode];
            set => Settings.PlannedDisplayMode = value.Item1;
        }

        public Tuple<AnimeListDisplayModes, string> SelectedDefaultViewForAll
        {
            get => DisplayModes[(int)Settings.AllDisplayMode];
            set => Settings.AllDisplayMode = value.Item1;
        }

        public bool LockDisplayMode
        {
            get => Settings.LockDisplayMode;
            set => Settings.LockDisplayMode = value;
        }

        /// <summary>
        ///     Options for the "Start page" picker. The three values are the ones already
        ///     understood by App.xaml.cs and LogInViewModel.NavigateToStartPage, so a stored
        ///     value can never drift out of the set the navigation understands.
        /// </summary>
        public string[] StartPageOptions { get; } = { "Discover", "Anime list", "Manga list" };

        private static readonly string[] StartPageValues = { "discover", "anime", "manga" };

        public string StartPageOption
        {
            get
            {
                var stored = Settings.DefaultMenuTab ?? "anime";
                var index = Array.IndexOf(StartPageValues, stored);
                return StartPageOptions[index < 0 ? 0 : index];
            }
            set
            {
                var index = StartPageOptions.IndexOf(value);
                if (index < 0)
                    return;
                Settings.DefaultMenuTab = StartPageValues[index];
                RaisePropertyChanged(() => StartPageOption);
            }
        }

        public bool DisplaySeasonWithType
        {
            get => Settings.DisplaySeasonWithType;
            set
            {
                Settings.DisplaySeasonWithType = value;
                RaisePropertyChanged(() => DisplaySeasonWithType);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool ShowFormatTag
        {
            get => Settings.ShowFormatTag;
            set
            {
                Settings.ShowFormatTag = value;
                RaisePropertyChanged(() => ShowFormatTag);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool ShowAiredEpisodes
        {
            get => Settings.ShowAiredEpisodes;
            set
            {
                Settings.ShowAiredEpisodes = value;
                RaisePropertyChanged(() => ShowAiredEpisodes);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool ShowAiringCountdown
        {
            get => Settings.ShowAiringCountdown;
            set
            {
                Settings.ShowAiringCountdown = value;
                RaisePropertyChanged(() => ShowAiringCountdown);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public int AirCountdownGranularityIndex
        {
            get => Settings.AirCountdownGranularity;
            set
            {
                if (value < 0 || value > 2) return;
                Settings.AirCountdownGranularity = value;
                RaisePropertyChanged(() => AirCountdownGranularityIndex);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public string[] AirCountdownGranularityOptions { get; } = new[]
        {
            "Compact (e.g. 1D, 5H, 30M)",
            "Days & hours (e.g. 1D 5H)",
            "Days, hours & minutes (e.g. 1D 5H 30M)"
        };

        public bool ShowPosterTags
        {
            get => Settings.ShowPosterTags;
            set
            {
                Settings.ShowPosterTags = value;
                RaisePropertyChanged(() => ShowPosterTags);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool ShowPosterNotes
        {
            get => Settings.ShowPosterNotes;
            set
            {
                Settings.ShowPosterNotes = value;
                RaisePropertyChanged(() => ShowPosterNotes);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public int PosterScoreDisplayIndex
        {
            get => Settings.PosterScoreDisplay;
            set
            {
                if (value < 0 || value > 3) return;
                Settings.PosterScoreDisplay = value;
                RaisePropertyChanged(() => PosterScoreDisplayIndex);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public string[] PosterScoreDisplayOptions { get; } = new[]
        {
            "Community score (Mean)",
            "Personal score (Your rating)",
            "Hidden (No score chip)",
            "Both (Community | Personal)"
        };

        public int PosterQuickStepModeIndex
        {
            get => Settings.PosterQuickStepMode;
            set
            {
                if (value < 0 || value > 3) return;
                Settings.PosterQuickStepMode = value;
                RaisePropertyChanged(() => PosterQuickStepModeIndex);
            }
        }

        public string[] PosterQuickStepModeOptions { get; } = new[]
        {
            "Off (Disabled)",
            "+ large only",
            "+ large / - small",
            "+ and - equal size"
        };

        public int PosterListLayoutModeIndex
        {
            get => Settings.PosterListLayoutMode;
            set
            {
                if (value < 0 || value > 1) return;
                Settings.PosterListLayoutMode = value;
                RaisePropertyChanged(() => PosterListLayoutModeIndex);
                RaisePropertyChanged(() => IsGridLayoutSelected);
            }
        }

        public bool IsGridLayoutSelected => Settings.PosterListLayoutMode == 0;

        public string[] PosterListLayoutModeOptions { get; } = new[]
        {
            "Grid",
            "Detailed List"
        };

        public static readonly int[] PosterGridSpacingValues = new[] { 0, 2, 4, 8, 12 };

        public string[] PosterGridSpacingOptions { get; } = new[]
        {
            "None (0 dp · Seamless)",
            "Minimal (2 dp)",
            "Compact (4 dp)",
            "Standard (8 dp)",
            "Spacious (12 dp)"
        };

        public int PosterGridSpacingIndex
        {
            get
            {
                var dp = Settings.PosterGridSpacingDp;
                var idx = Array.IndexOf(PosterGridSpacingValues, dp);
                return idx >= 0 ? idx : (dp > 0 ? 3 : 0);
            }
            set
            {
                if (value < 0 || value >= PosterGridSpacingValues.Length)
                    return;
                var dp = PosterGridSpacingValues[value];
                if (Settings.PosterGridSpacingDp == dp)
                    return;
                Settings.PosterGridSpacingDp = dp;
                RaisePropertyChanged(() => PosterGridSpacingIndex);
                RaisePropertyChanged(() => PosterGridSpacing);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool PosterGridSpacing
        {
            get => Settings.PosterGridSpacing;
            set
            {
                if (Settings.PosterGridSpacing == value)
                    return;
                Settings.PosterGridSpacing = value;
                RaisePropertyChanged(() => PosterGridSpacing);
                RaisePropertyChanged(() => PosterGridSpacingIndex);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool RoundedPosters
        {
            get => Settings.RoundedPosters;
            set
            {
                if (Settings.RoundedPosters == value)
                    return;
                Settings.RoundedPosters = value;
                RaisePropertyChanged(() => RoundedPosters);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool PosterTitleBelow
        {
            get => Settings.PosterTitleBelow;
            set
            {
                if (Settings.PosterTitleBelow == value)
                    return;
                Settings.PosterTitleBelow = value;
                RaisePropertyChanged(() => PosterTitleBelow);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool ShowPosterProgressBar
        {
            get => Settings.ShowPosterProgressBar;
            set
            {
                if (Settings.ShowPosterProgressBar == value)
                    return;
                Settings.ShowPosterProgressBar = value;
                RaisePropertyChanged(() => ShowPosterProgressBar);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public int GridColumnsIndex
        {
            get => Settings.GridColumns switch
            {
                2 => 1,
                3 => 2,
                4 => 3,
                5 => 4,
                _ => 0
            };
            set
            {
                if (value < 0 || value > 4) return;
                var columns = value switch
                {
                    1 => 2,
                    2 => 3,
                    3 => 4,
                    4 => 5,
                    _ => 0
                };
                Settings.GridColumns = columns;
                RaisePropertyChanged(() => GridColumnsIndex);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public string[] GridColumnsOptions { get; } = new[]
        {
            "Auto (Responsive)",
            "2 columns (Large)",
            "3 columns (Classic)",
            "4 columns (Compact)",
            "5 columns (Very compact)"
        };

        public string[] LibrarySortOptions { get; } = new[]
        {
            "Title (A → Z)",
            "Personal score (Highest first)",
            "Community score (Highest first)",
            "Last updated (Most recent first)",
            "Episodes / Volumes (Most first)",
            "Start date (Newest first)",
            "Completion date (Newest first)"
        };

        public int LibrarySortIndex
        {
            get => Settings.AnimeSortOrder switch
            {
                SortOptions.SortTitle => 0,
                SortOptions.SortScore => 1,
                SortOptions.SortGlobalScore => 2,
                SortOptions.SortLastWatched => 3,
                SortOptions.SortWatched => 4,
                SortOptions.SortStartDate => 5,
                SortOptions.SortEndDate => 6,
                _ => 0
            };
            set
            {
                var option = value switch
                {
                    0 => SortOptions.SortTitle,
                    1 => SortOptions.SortScore,
                    2 => SortOptions.SortGlobalScore,
                    3 => SortOptions.SortLastWatched,
                    4 => SortOptions.SortWatched,
                    5 => SortOptions.SortStartDate,
                    6 => SortOptions.SortEndDate,
                    _ => SortOptions.SortTitle
                };
                Settings.AnimeSortOrder = option;
                Settings.MangaSortOrder = option;
                RaisePropertyChanged(() => LibrarySortIndex);
                try
                {
                    if (ViewModelLocator.AnimeList != null)
                    {
                        ViewModelLocator.AnimeList.SetSortOrder(option);
                        ViewModelLocator.AnimeList.InvalidatePreviews();
                        ViewModelLocator.AnimeList.RefreshList();
                    }
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("SettingsViewModelBase", "MALPLUS sort setting refresh failed: " + ex.Message);
                }
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool IndividualSortPerList
        {
            get => Settings.IndividualSortPerList;
            set
            {
                if (Settings.IndividualSortPerList == value) return;
                Settings.IndividualSortPerList = value;
                RaisePropertyChanged(() => IndividualSortPerList);
                InvalidateSettings(resetData: false, refreshTitles: false);
                try
                {
                    if (ViewModelLocator.AnimeList != null)
                    {
                        ViewModelLocator.AnimeList.SetSortOrder(null);
                        ViewModelLocator.AnimeList.InvalidatePreviews();
                        ViewModelLocator.AnimeList.RefreshList();
                    }
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("SettingsViewModelBase", "MALPLUS individual sort toggle failed: " + ex.Message);
                }
            }
        }
    }
}

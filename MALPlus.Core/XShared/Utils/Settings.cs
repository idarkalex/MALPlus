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
    public static class Settings
    {
        private static readonly IApplicationDataService ApplicationDataService;

        static Settings()
        {
            ApplicationDataService = ResourceLocator.ApplicationDataService;
        }

        public static ApiType SelectedApiType
        {
            get
            {
                try
                {
                    return (ApiType)(ApplicationDataService["SelectedApiType"] ?? ApiType.Mal);
                }
                catch (Exception) //in case of testing
                {
                    return ApiType.Mal;
                }
            }
            set
            {
                if (SelectedApiType == value)
                    return;
                ApplicationDataService["SelectedApiType"] = (int)value;
                Query.CurrentApiType = value;
                ViewModelLocator.AnimeDetails.UpdateScoreFlyoutChoices();
                AnimeItemViewModel.UpdateScoreFlyoutChoices();
                ViewModelLocator.GeneralHamburger.UpdateApiDependentButtons();
                if (AnimeSortOrder == SortOptions.SortLastWatched)
                    AnimeSortOrder = SortOptions.SortTitle;
            }
        }

        public static string ApiToken
        {
            get => (string)(ApplicationDataService[nameof(ApiToken)] ?? null);
            set => ApplicationDataService[nameof(ApiToken)] = value;
        }

        public static long ApiTokenExpires
        {
            get => (long)(ApplicationDataService[nameof(ApiTokenExpires)] ?? 0L);
            set => ApplicationDataService[nameof(ApiTokenExpires)] = value;
        }

        public static string RefreshToken
        {
            get => (string)(ApplicationDataService[nameof(RefreshToken)] ?? null);
            set => ApplicationDataService[nameof(RefreshToken)] = value;
        }

        public static int CachePersitence
        {
            get => (int)(ApplicationDataService["CachePersistency"] ?? 7200);
            set => ApplicationDataService["CachePersistency"] = value;
        }

        public static int SelectedTheme
        {
            get
            {
                // MAL+ default: always Dark theme (1)
                return (int)(ApplicationDataService["SelectedTheme"] ?? 1);
            }
            set => ApplicationDataService["SelectedTheme"] = value;
        }

        public static int AppTheme
        {
            get => (int)(ApplicationDataService[nameof(AppTheme)] ?? (DarkThemeAmoled ? (DarkThemeAmoledRealDark ? 2 : 1) : 0));
            set
            {
                ApplicationDataService[nameof(AppTheme)] = value;
                DarkThemeAmoled = value != 0;
                DarkThemeAmoledRealDark = value == 2;
            }
        }

        public static bool DarkThemeAmoled
        {
            get => (bool)(ApplicationDataService[nameof(DarkThemeAmoled)] ?? false);
            set => ApplicationDataService[nameof(DarkThemeAmoled)] = value;
        }

        public static bool DarkThemeAmoledRealDark
        {
            get => (bool)(ApplicationDataService[nameof(DarkThemeAmoledRealDark)] ?? true);
            set => ApplicationDataService[nameof(DarkThemeAmoledRealDark)] = value;
        }

        public static bool IsCachingEnabled
        {
            get => (bool)(ApplicationDataService["EnableCache"] ?? true);
            set => ApplicationDataService["EnableCache"] = value;
        }

        public static SortOptions AnimeSortOrder
        {
            get => (SortOptions)(int)(ApplicationDataService["SortOrder"] ?? 0);
            set => ApplicationDataService["SortOrder"] = (int)value;
        }

        public static SortOptions MangaSortOrder
        {
            get => (SortOptions)(int)(ApplicationDataService["SortOrderM"] ?? 0);
            set => ApplicationDataService["SortOrderM"] = (int)value;
        }

        public static bool PreferEnglishTitles
        {
            get => (bool)(ApplicationDataService[nameof(PreferEnglishTitles)] ?? false);
            set => ApplicationDataService[nameof(PreferEnglishTitles)] = value;
        }

        public static bool IsSortDescending
        {
            get => (bool)(ApplicationDataService["SortDescending"] ?? false);
            set => ApplicationDataService["SortDescending"] = value;
        }

        public static bool ShowPriorities
        {
            get => (bool)(ApplicationDataService[nameof(ShowPriorities)] ?? true);
            set => ApplicationDataService[nameof(ShowPriorities)] = value;
        }

        public static bool ShowLowPriorities
        {
            get => (bool)(ApplicationDataService[nameof(ShowLowPriorities)] ?? false);
            set => ApplicationDataService[nameof(ShowLowPriorities)] = value;
        }

        public static bool IsMangaSortDescending
        {
            get => (bool)(ApplicationDataService["SortDescendingM"] ?? false);
            set => ApplicationDataService["SortDescendingM"] = value;
        }

        public static bool IndividualSortPerList
        {
            get => (bool)(ApplicationDataService[nameof(IndividualSortPerList)] ?? false);
            set => ApplicationDataService[nameof(IndividualSortPerList)] = value;
        }

        public static bool TryGetPerListSort(bool isManga, AnimeStatus status, out SortOptions sortOption, out bool sortDescending)
        {
            if (!IndividualSortPerList)
            {
                sortOption = isManga ? MangaSortOrder : AnimeSortOrder;
                sortDescending = isManga ? IsMangaSortDescending : IsSortDescending;
                return false;
            }

            var prefix = isManga ? "Manga" : "Anime";
            var keyOpt = $"{prefix}_SortOpt_{status}";
            var keyDesc = $"{prefix}_SortDesc_{status}";

            var storedOpt = ApplicationDataService[keyOpt];
            var storedDesc = ApplicationDataService[keyDesc];

            if (storedOpt != null)
            {
                sortOption = (SortOptions)(int)storedOpt;
                sortDescending = storedDesc != null ? (bool)storedDesc : AnimeListViewModel.ResolveDefaultSortDescending(sortOption, isManga);
                return true;
            }

            sortOption = isManga ? MangaSortOrder : AnimeSortOrder;
            sortDescending = isManga ? IsMangaSortDescending : IsSortDescending;
            return false;
        }

        public static void SetPerListSort(bool isManga, AnimeStatus status, SortOptions sortOption, bool sortDescending)
        {
            var prefix = isManga ? "Manga" : "Anime";
            ApplicationDataService[$"{prefix}_SortOpt_{status}"] = (int)sortOption;
            ApplicationDataService[$"{prefix}_SortDesc_{status}"] = sortDescending;
        }

        public static void ClearPerListSorts()
        {
            var statuses = new[] { AnimeStatus.Watching, AnimeStatus.Completed, AnimeStatus.OnHold, AnimeStatus.Dropped, AnimeStatus.PlanToWatch, AnimeStatus.AllOrAiring };
            foreach (var st in statuses)
            {
                ApplicationDataService[$"Anime_SortOpt_{st}"] = null;
                ApplicationDataService[$"Anime_SortDesc_{st}"] = null;
                ApplicationDataService[$"Manga_SortOpt_{st}"] = null;
                ApplicationDataService[$"Manga_SortDesc_{st}"] = null;
            }
        }

        public static bool MangaFocusVolumes
        {
            get => (bool)(ApplicationDataService["MangaFocusVolumes"] ?? false);
            set => ApplicationDataService["MangaFocusVolumes"] = value;
        }

        public static int DefaultAnimeFilter
        {
            get => (int)(ApplicationDataService["DefaultFilter"] ?? (int)AnimeStatus.Watching);
            set => ApplicationDataService["DefaultFilter"] = value;
        }

        public static int DefaultMangaFilter
        {
            get => (int)(ApplicationDataService["DefaultFilterM"] ?? (int)AnimeStatus.Watching);
            set => ApplicationDataService["DefaultFilterM"] = value;
        }

        public static int ReviewsToPull
        {
            get => (int)(ApplicationDataService["ReviewsToPull"] ?? 99);
            set => ApplicationDataService["ReviewsToPull"] = value;
        }

        public static int RecommsToPull
        {
            get => (int)(ApplicationDataService["RecommsToPull"] ?? 99);
            set => ApplicationDataService["RecommsToPull"] = value;
        }

        public static int SeasonalToPull
        {
            get => (int)(ApplicationDataService["SeasonalToPull"] ?? 45);
            set => ApplicationDataService["SeasonalToPull"] = value;
        }

        public static int AirDayOffset
        {
            get => (int)(ApplicationDataService["AirDayOffset"] ?? 0);
            set => ApplicationDataService["AirDayOffset"] = value;
        }

        public static int AiringNotificationOffset
        {
            get => (int)(ApplicationDataService[nameof(AiringNotificationOffset)] ?? 0);
            set => ApplicationDataService[nameof(AiringNotificationOffset)] = value;
        }

        public static string DefaultMenuTab
        {
            get => (string)(ApplicationDataService["DefaultMenuTab"] ?? "discover");
            set => ApplicationDataService["DefaultMenuTab"] = value;
        }

        public static bool DetailsAutoLoadDetails // hehe
        {
            get => (bool)(ApplicationDataService["DetailsAutoLoadDetails"] ?? false);
            set => ApplicationDataService["DetailsAutoLoadDetails"] = value;
        }

        public static bool DetailsAutoLoadReviews
        {
            get => (bool)(ApplicationDataService["DetailsAutoLoadReviews"] ?? false);
            set => ApplicationDataService["DetailsAutoLoadReviews"] = value;
        }

        public static bool DetailsAutoLoadRelated
        {
            get => (bool)(ApplicationDataService["DetailsAutoLoadRelated"] ?? false);
            set => ApplicationDataService["DetailsAutoLoadRelated"] = value;
        }

        public static bool DetailsAutoLoadRecomms
        {
            get => (bool)(ApplicationDataService["DetailsAutoLoadRecomms"] ?? false);
            set => ApplicationDataService["DetailsAutoLoadRecomms"] = value;
        }

        public static bool HideFilterSelectionFlyout
        {
            get => (bool)(ApplicationDataService["HideFilterSelectionFlyout"] ?? false);
            set => ApplicationDataService["HideFilterSelectionFlyout"] = value;
        }

        public static bool HideViewSelectionFlyout
        {
            get => (bool)(ApplicationDataService["HideViewSelectionFlyout"] ?? true);
            set => ApplicationDataService["HideViewSelectionFlyout"] = value;
        }

        public static bool HideSortingSelectionFlyout
        {
            get => (bool)(ApplicationDataService["HideSortingSelectionFlyout"] ?? false);
            set => ApplicationDataService["HideSortingSelectionFlyout"] = value;
        }

        public static bool HamburgerAnimeFiltersExpanded
        {
            get => (bool)(ApplicationDataService["HamburgerAnimeFiltersExpanded"] ?? false);
            set => ApplicationDataService["HamburgerAnimeFiltersExpanded"] = value;
        }

        public static bool HamburgerTopCategoriesExpanded
        {
            get => (bool)(ApplicationDataService["HamburgerTopCategoriesExpanded"] ?? true);
            set => ApplicationDataService["HamburgerTopCategoriesExpanded"] = value;
        }

        public static bool AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse
        {
            get => (bool)
                (ApplicationDataService[
                     "AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse"] ?? false);
            set =>
                ApplicationDataService["AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse"] = value;
        }

        public static bool HamburgerMangaFiltersExpanded
        {
            get => (bool)(ApplicationDataService["HamburgerMangaFiltersExpanded"] ?? false);
            set => ApplicationDataService["HamburgerMangaFiltersExpanded"] = value;
        }

        public static bool HamburgerHideMangaSection
        {
            get => (bool)(ApplicationDataService["HamburgerHideMangaSection"] ?? false);
            set => ApplicationDataService["HamburgerHideMangaSection"] = value;
        }

        public static bool HamburgerMenuDefaultPaneState
        {
            get => (bool)(ApplicationDataService["HamburgerMenuDefaultPaneState"] ?? true);
            set => ApplicationDataService["HamburgerMenuDefaultPaneState"] = value;
        }

        public static DataSource PrefferedDataSource
        {
            get => (DataSource)
                (ApplicationDataService["PrefferedDataSource"] ?? DataSource.AnnHum);
            set => ApplicationDataService["PrefferedDataSource"] = (int)value;
        }

        public static bool EnableHearthAnimation
        {
            get => (bool)(ApplicationDataService["EnableHearthAnimation"] ?? true);
            set => ApplicationDataService["EnableHearthAnimation"] = value;
        }

        public static bool EnableSwipeToIncDec
        {
            get => (bool)(ApplicationDataService["EnableSwipeToIncDec"] ?? true);
            set => ApplicationDataService["EnableSwipeToIncDec"] = value;
        }

        public static bool ReverseSwipingDirection
        {
            get => (bool)(ApplicationDataService[nameof(ReverseSwipingDirection)] ?? false);
            set => ApplicationDataService[nameof(ReverseSwipingDirection)] = value;
        }

        public static bool DisplayScoreDialogAfterCompletion
        {
            get => (bool)(ApplicationDataService[nameof(DisplayScoreDialogAfterCompletion)] ?? false);
            set => ApplicationDataService[nameof(DisplayScoreDialogAfterCompletion)] = value;
        }

        public static bool EnableOfflineSync
        {
            get => false;
            set => ApplicationDataService[nameof(EnableOfflineSync)] = value;
        }

        public static bool AnimeSyncRequired
        {
            get => (bool)(ApplicationDataService[nameof(AnimeSyncRequired)] ?? false);
            set => ApplicationDataService[nameof(AnimeSyncRequired)] = value;
        }

        public static bool MangaSyncRequired
        {
            get => (bool)(ApplicationDataService[nameof(MangaSyncRequired)] ?? false);
            set => ApplicationDataService[nameof(MangaSyncRequired)] = value;
        }

        public static bool HideGlobalScoreInDetailsWhenNotRated
        {
            get => (bool)(ApplicationDataService[nameof(HideGlobalScoreInDetailsWhenNotRated)] ?? false);
            set => ApplicationDataService[nameof(HideGlobalScoreInDetailsWhenNotRated)] = value;
        }

        public static bool HideDecrementButtons
        {
            get => (bool)(ApplicationDataService[nameof(HideDecrementButtons)] ?? false);
            set => ApplicationDataService[nameof(HideDecrementButtons)] = value;
        }

        public static bool DontAskToMoveOnHoldEntries
        {
            get => (bool)(ApplicationDataService[nameof(DontAskToMoveOnHoldEntries)] ?? false);
            set => ApplicationDataService[nameof(DontAskToMoveOnHoldEntries)] = value;
        }

        public static bool SqueezeOneMoreGridItem
        {
            get => (bool)(ApplicationDataService[nameof(SqueezeOneMoreGridItem)] ?? false);
            set => ApplicationDataService[nameof(SqueezeOneMoreGridItem)] = value;
        }

        public static bool DisplayUnsetScores
        {
            get => (bool)(ApplicationDataService[nameof(DisplayUnsetScores)] ?? true);
            set => ApplicationDataService[nameof(DisplayUnsetScores)] = value;
        }

        public static bool DetailsListRecomsView
        {
            get => (bool)(ApplicationDataService["DetailsListRecomsView"] ?? true);
            set => ApplicationDataService["DetailsListRecomsView"] = value;
        }

        public static bool DetailsListReviewsView
        {
            get => (bool)(ApplicationDataService["DetailsListReviewsView"] ?? true);
            set => ApplicationDataService["DetailsListReviewsView"] = value;
        }

        public static bool EnsureRandomizerAlwaysSelectsWinner
        {
            get => (bool)(ApplicationDataService["EnsureRandomizerAlwaysSelectsWinner"] ?? false);
            set => ApplicationDataService["EnsureRandomizerAlwaysSelectsWinner"] = value;
        }

        public static bool PullHigherQualityImagesDefault = true;

        public static bool PullHigherQualityImages
        {
            get => (bool)(ApplicationDataService["PullHigherQualityImages"] ?? PullHigherQualityImagesDefault);
            set => ApplicationDataService["PullHigherQualityImages"] = value;
        }

        public static bool ForceSearchIntoOffPage
        {
            get => (bool)(ApplicationDataService[nameof(ForceSearchIntoOffPage)] ?? false);
            set => ApplicationDataService[nameof(ForceSearchIntoOffPage)] = value;
        }

        public static string AppVersion
        {
            get => ApplicationDataService["AppVersion"] as string;
            set => ApplicationDataService["AppVersion"] = value;
        }

        public static AnimeStatus DefaultStatusAfterAdding
        {
            get => (AnimeStatus)((int?)ApplicationDataService[nameof(DefaultStatusAfterAdding)] ?? 6);
            set => ApplicationDataService[nameof(DefaultStatusAfterAdding)] = (int)value;
        }

        #region Views

        public static AnimeListDisplayModes WatchingDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["WatchingDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["WatchingDisplayMode"] = (int)value;
        }

        public static AnimeListDisplayModes CompletedDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["CompletedDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["CompletedDisplayMode"] = (int)value;
        }

        public static AnimeListDisplayModes OnHoldDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["OnHoldDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["OnHoldDisplayMode"] = (int)value;
        }

        public static AnimeListDisplayModes DroppedDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["DroppedDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["DroppedDisplayMode"] = (int)value;
        }

        public static AnimeListDisplayModes PlannedDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["PlannedDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["PlannedDisplayMode"] = (int)value;
        }

        public static AnimeListDisplayModes AllDisplayMode
        {
            get => (AnimeListDisplayModes)
                (ApplicationDataService["AllDisplayMode"] ??
                 AnimeListDisplayModes.IndefiniteGrid);
            set => ApplicationDataService["AllDisplayMode"] = (int)value;
        }

        public static bool LockDisplayMode
        {
            get => (bool)(ApplicationDataService["LockDisplayMode"] ?? false);
            set => ApplicationDataService["LockDisplayMode"] = value;
        }

        public static bool AutoDescendingSorting
        {
            get => (bool)(ApplicationDataService["AutoDescendingSorting"] ?? true);
            set => ApplicationDataService["AutoDescendingSorting"] = value;
        }

        public static bool DisplaySeasonWithType
        {
            // Temporarily disabled as an active option while keeping setting intact for future re-enable.
            get => false;
            set => ApplicationDataService["DisplaySeasonWithType"] = value;
        }

        public static bool ShowFormatTag
        {
            get => (bool)(ApplicationDataService["ShowFormatTag"] ?? true);
            set => ApplicationDataService["ShowFormatTag"] = value;
        }

        public static int PosterScoreDisplay
        {
            get => (int)(ApplicationDataService["PosterScoreDisplay"] ?? 0);
            set => ApplicationDataService["PosterScoreDisplay"] = value;
        }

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

        public static bool ShowAiredEpisodes
        {
            get => (bool)(ApplicationDataService["ShowAiredEpisodes"] ?? false);
            set => ApplicationDataService["ShowAiredEpisodes"] = value;
        }

        public static bool ShowAiringCountdown
        {
            get => (bool)(ApplicationDataService["ShowAiringCountdown"] ?? true);
            set => ApplicationDataService["ShowAiringCountdown"] = value;
        }

        public static bool ShowPosterTags
        {
            get => (bool)(ApplicationDataService["ShowPosterTags"] ?? false);
            set => ApplicationDataService["ShowPosterTags"] = value;
        }

        public static bool ShowPosterNotes
        {
            get => (bool)(ApplicationDataService["ShowPosterNotes"] ?? false);
            set => ApplicationDataService["ShowPosterNotes"] = value;
        }

        public static bool EnableImageCache
        {
            get => (bool)(ApplicationDataService["EnableImageCache"] ?? true);
            set => ApplicationDataService["EnableImageCache"] = value;
        }

        #endregion Views

        #region RatePopUp

        public static bool RatePopUpEnable
        {
            get => (bool)(ApplicationDataService["RatePopUpEnable"] ?? true);
            set => ApplicationDataService["RatePopUpEnable"] = value;
        }

        public static int RatePopUpStartupCounter
        {
            get => (int)(ApplicationDataService["RatePopUpStartupCounter"] ?? 0);
            set => ApplicationDataService["RatePopUpStartupCounter"] = value;
        }

        public static int DonatePopUpStartupCounter
        {
            get => (int)(ApplicationDataService["DonatePopUpStartupCounter"] ?? 0);
            set => ApplicationDataService["DonatePopUpStartupCounter"] = value;
        }

        public static bool Donated
        {
            get => (bool)(ApplicationDataService["Donated"] ?? false);
            set => ApplicationDataService["Donated"] = value;
        }

        #endregion RatePopUp

        #region StartEndDates

        public static bool SetStartDateOnWatching
        {
            get => (bool)(ApplicationDataService["SetStartDateOnWatching"] ?? true);
            set => ApplicationDataService["SetStartDateOnWatching"] = value;
        }

        public static bool SetStartDateOnListAdd
        {
            get => (bool)(ApplicationDataService["SetStartDateOnListAdd"] ?? false);
            set => ApplicationDataService["SetStartDateOnListAdd"] = value;
        }

        public static bool SetEndDateOnDropped
        {
            get => (bool)(ApplicationDataService["SetEndDateOnDropped"] ?? false);
            set => ApplicationDataService["SetEndDateOnDropped"] = value;
        }

        public static bool SetEndDateOnCompleted
        {
            get => (bool)(ApplicationDataService["SetEndDateOnCompleted"] ?? true);
            set => ApplicationDataService["SetEndDateOnCompleted"] = value;
        }

        public static bool OverrideValidStartEndDate
        {
            get => (bool)(ApplicationDataService["OverrideValidStartEndDate"] ?? false);
            set => ApplicationDataService["OverrideValidStartEndDate"] = value;
        }

        #endregion StartEndDates

        #region Calendar

        public static bool CalendarIncludeWatching
        {
            get => (bool)(ApplicationDataService["CalendarIncludeWatching"] ?? true);
            set => ApplicationDataService["CalendarIncludeWatching"] = value;
        }

        public static bool CalendarIncludePlanned
        {
            get => (bool)(ApplicationDataService["CalendarIncludePlanned"] ?? true);
            set => ApplicationDataService["CalendarIncludePlanned"] = value;
        }

        public static bool CalendarSwitchMonSun
        {
            get => (bool)(ApplicationDataService["CalendarSwitchMonSun"] ?? false);
            set => ApplicationDataService["CalendarSwitchMonSun"] = value;
        }

        public static bool CalendarStartOnToday
        {
            get => (bool)(ApplicationDataService["CalendarStartOnToday"] ?? true);
            set => ApplicationDataService["CalendarStartOnToday"] = value;
        }

        public static bool CalendarRemoveEmptyDays
        {
            get => (bool)(ApplicationDataService["CalendarRemoveEmptyDays"] ?? true);
            set => ApplicationDataService["CalendarRemoveEmptyDays"] = value;
        }

        public static bool CalendarPullExactAiringTime
        {
            get => (bool)(ApplicationDataService[nameof(CalendarPullExactAiringTime)] ?? true);
            set => ApplicationDataService[nameof(CalendarPullExactAiringTime)] = value;
        }

        public static int CalendarMaxItems
        {
            get => (int)(ApplicationDataService[nameof(CalendarMaxItems)] ?? 40);
            set => ApplicationDataService[nameof(CalendarMaxItems)] = value;
        }

        public static bool CalendarShowAllAiring
        {
            get => (bool)(ApplicationDataService[nameof(CalendarShowAllAiring)] ?? false);
            set => ApplicationDataService[nameof(CalendarShowAllAiring)] = value;
        }

        /// <summary>
        ///     IANA id used to bucket the calendar by weekday. Empty means "follow the device zone".
        ///     The airing instants themselves are absolute, so this only changes which day column
        ///     an entry lands in: MAL publishes the broadcast slot in JST, so a 07:30 JST Tuesday
        ///     show airs Monday night for anyone west of Tokyo.
        /// </summary>
        public static string CalendarTimeZoneId
        {
            get => ApplicationDataService[nameof(CalendarTimeZoneId)] as string ?? "";
            set => ApplicationDataService[nameof(CalendarTimeZoneId)] = value ?? "";
        }

        /// <summary>
        ///     Tab the details page warms up first. It only changes WHERE the background chain
        ///     starts, never the order: the canonical sequence is General, Details, Episodes,
        ///     Reviews, Recommendations, Related, Characters, Staff.
        /// </summary>
        public static int DetailsLastTab
        {
            get
            {
                try { return Math.Max(0, Math.Min(7, (int)(ApplicationDataService[nameof(DetailsLastTab)] ?? 0))); }
                catch { return 0; }
            }
            set => ApplicationDataService[nameof(DetailsLastTab)] = value;
        }

        #endregion Calendar
        #region Articles

        public static bool ArticlesLaunchExternalLinks
        {
            get => (bool)(ApplicationDataService["ArticlesLaunchExternalLinks"] ?? true);
            set => ApplicationDataService["ArticlesLaunchExternalLinks"] = value;
        }

        public static bool ArticlesDisplayScrollBar
        {
            get => (bool)(ApplicationDataService["ArticlesDisplayScrollBar"] ?? false);
            set => ApplicationDataService["ArticlesDisplayScrollBar"] = value;
        }

        #endregion Articles

        #region Favs

        public static bool SyncFavsFromTimeToTime
        {
            get => (bool)(ApplicationDataService["SyncFavsFromTimeToTime"] ?? true);
            set => ApplicationDataService["SyncFavsFromTimeToTime"] = value;
        }

        public static int LastFavTimeSync //ticks
        {
            get => (int)(ApplicationDataService["LastFavTimeSync"] ?? 0);
            set => ApplicationDataService["LastFavTimeSync"] = value;
        }

        #endregion Favs

        #region Forums

        public static string ForumsPinnedBoards
        {
            get => (string)(ApplicationDataService["ForumsPinnedBoards"] ?? "");
            set => ApplicationDataService["ForumsPinnedBoards"] = value;
        }

        public static bool PullPeekPostsOnStartup
        {
            get => (bool)(ApplicationDataService[nameof(PullPeekPostsOnStartup)] ?? true);
            set => ApplicationDataService[nameof(PullPeekPostsOnStartup)] = value;
        }

        public static bool ForumsSearchOnCopy
        {
            get => (bool)(ApplicationDataService[nameof(ForumsSearchOnCopy)] ?? true);
            set => ApplicationDataService[nameof(ForumsSearchOnCopy)] = value;
        }

        public static bool ForumsAllowSignatures
        {
            get => (bool)(ApplicationDataService[nameof(ForumsAllowSignatures)] ?? true);
            set => ApplicationDataService[nameof(ForumsAllowSignatures)] = value;
        }

        #endregion Forums

        #region Notifiations

        public static bool EnableNotifications
        {
            get => (bool)(ApplicationDataService[nameof(EnableNotifications)] ?? true);
            set => ApplicationDataService[nameof(EnableNotifications)] = value;
        }

        public static MalNotificationsTypes EnabledNotificationTypes
        {
            get => (MalNotificationsTypes)
                (ApplicationDataService[nameof(EnabledNotificationTypes)] ??
                 MalNotificationsTypes.ClubMessages | MalNotificationsTypes.ForumQuoute |
                 MalNotificationsTypes.FriendRequest | MalNotificationsTypes.Messages |
                 MalNotificationsTypes.FriendRequestAcceptDeny | MalNotificationsTypes.NewRelatedAnime |
                 MalNotificationsTypes.ProfileComment | MalNotificationsTypes.UserMentions |
                 MalNotificationsTypes.WatchedTopics | MalNotificationsTypes.NowAiring);
            set => ApplicationDataService[nameof(EnabledNotificationTypes)] = (int)value;
        }

        public static int NotificationsRefreshTime
        {
            get => (int)(ApplicationDataService[nameof(NotificationsRefreshTime)] ?? 60);
            set => ApplicationDataService[nameof(NotificationsRefreshTime)] = value;
        }

        public static bool NotificationCheckInRuntime
        {
            get => (bool)(ApplicationDataService[nameof(NotificationCheckInRuntime)] ?? true);
            set => ApplicationDataService[nameof(NotificationCheckInRuntime)] = value;
        }

        #endregion Notifiations

        #region Ads

        public static bool AdsEnable
        {
            get => (bool)(ApplicationDataService[nameof(AdsEnable)] ?? true);
            set => ApplicationDataService[nameof(AdsEnable)] = value;
        }

        public static int AdsSecondsPerDay
        {
            get => (int)(ApplicationDataService[nameof(AdsSecondsPerDay)] ?? 600);
            set => ApplicationDataService[nameof(AdsSecondsPerDay)] = value;
        }

        #endregion Ads

        #region Wallpapers

        public static List<WallpaperSources> EnabledWallpaperSources
        {
            get
            {
                var str = ApplicationDataService[nameof(EnabledWallpaperSources)] as string;
                if (string.IsNullOrEmpty(str))
                    str = "0;1;2;3;4;5;6";

                return str.Split(new[] { ";" }, StringSplitOptions.RemoveEmptyEntries).Select(source => (WallpaperSources)int.Parse(source)).ToList();
            }
            set
            {
                ApplicationDataService[nameof(EnabledWallpaperSources)] = string.Join(";",
                    value.Select(source => ((int)source).ToString()));
            }
        }

        public static int WallpapersBaseAmount
        {
            get => (int)(ApplicationDataService[nameof(WallpapersBaseAmount)] ?? (ViewModelLocator.Mobile ? 2 : 4));
            set => ApplicationDataService[nameof(WallpapersBaseAmount)] = value;
        }

        #endregion Wallpapers

        #region PopUpsPrompts

        public static bool WatchedEpsPromptEnable
        {
            get => (bool)(ApplicationDataService[nameof(WatchedEpsPromptEnable)] ?? true);
            set => ApplicationDataService[nameof(WatchedEpsPromptEnable)] = value;
        }

        public static bool WatchedEpsPromptProceedOnDisabled
        {
            get => (bool)(ApplicationDataService[nameof(WatchedEpsPromptProceedOnDisabled)] ?? false);
            set => ApplicationDataService[nameof(WatchedEpsPromptProceedOnDisabled)] = value;
        }

        public static bool StatusPromptEnable
        {
            get => (bool)(ApplicationDataService[nameof(StatusPromptEnable)] ?? true);
            set => ApplicationDataService[nameof(StatusPromptEnable)] = value;
        }

        public static bool StatusPromptProceedOnDisabled
        {
            get => (bool)(ApplicationDataService[nameof(StatusPromptProceedOnDisabled)] ?? false);
            set => ApplicationDataService[nameof(StatusPromptProceedOnDisabled)] = value;
        }

        public static bool EnableShareButton
        {
            get => (bool)(ApplicationDataService[nameof(EnableShareButton)] ?? true);
            set => ApplicationDataService[nameof(EnableShareButton)] = value;
        }

        public const int DefaultShareTimerDuration = 15;
        public const string DefaultShareTemplateWatched = "I've just watched episode {ep} of {title}. {url}";
        public const string DefaultShareTemplateRead = "I've just read chapter {ep} of {title}. {url}";
        public const string DefaultShareTemplateCompleted = "I've completed {title} with score of {score}/10. {url}";
        public const string DefaultShareTemplateRecommend = "Check out {title} on MyAnimeList! {url}";
        public const string DefaultShareCustomSuffix = "#MALPlus";

        public static int ShareTimerDuration
        {
            get => (int)(ApplicationDataService[nameof(ShareTimerDuration)] ?? DefaultShareTimerDuration);
            set => ApplicationDataService[nameof(ShareTimerDuration)] = value;
        }

        public static string ShareTemplateWatched
        {
            get => (string)(ApplicationDataService[nameof(ShareTemplateWatched)] ?? DefaultShareTemplateWatched);
            set => ApplicationDataService[nameof(ShareTemplateWatched)] = value;
        }

        public static string ShareTemplateRead
        {
            get => (string)(ApplicationDataService[nameof(ShareTemplateRead)] ?? DefaultShareTemplateRead);
            set => ApplicationDataService[nameof(ShareTemplateRead)] = value;
        }

        public static string ShareTemplateCompleted
        {
            get => (string)(ApplicationDataService[nameof(ShareTemplateCompleted)] ?? DefaultShareTemplateCompleted);
            set => ApplicationDataService[nameof(ShareTemplateCompleted)] = value;
        }

        public static string ShareTemplateRecommend
        {
            get => (string)(ApplicationDataService[nameof(ShareTemplateRecommend)] ?? DefaultShareTemplateRecommend);
            set => ApplicationDataService[nameof(ShareTemplateRecommend)] = value;
        }

        public static string ShareCustomSuffix
        {
            get
            {
                var val = ApplicationDataService[nameof(ShareCustomSuffix)] as string;
                return string.IsNullOrWhiteSpace(val) ? DefaultShareCustomSuffix : val;
            }
            set => ApplicationDataService[nameof(ShareCustomSuffix)] = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        #endregion PopUpsPrompts

        #region Feeds

        public static bool FeedsIncludePinnedProfiles
        {
            get => (bool)(ApplicationDataService[nameof(FeedsIncludePinnedProfiles)] ?? false);
            set => ApplicationDataService[nameof(FeedsIncludePinnedProfiles)] = value;
        }

        public static int FeedsMaxEntries
        {
            get => (int)(ApplicationDataService[nameof(FeedsMaxEntries)] ?? 5);
            set => ApplicationDataService[nameof(FeedsMaxEntries)] = value;
        }

        public static int FeedsMaxEntryAge
        {
            get => (int)(ApplicationDataService[nameof(FeedsMaxEntryAge)] ?? 7);
            set => ApplicationDataService[nameof(FeedsMaxEntryAge)] = value;
        }

        #endregion Feeds

        #region Android

        public static bool MakeGridItemsSmaller
        {
            get => (bool)(ApplicationDataService[nameof(MakeGridItemsSmaller)] ?? true);
            set => ApplicationDataService[nameof(MakeGridItemsSmaller)] = value;
        }

        public static bool AskBeforeSendingCrashReports
        {
            get => (bool)(ApplicationDataService[nameof(AskBeforeSendingCrashReports)] ?? true);
            set => ApplicationDataService[nameof(AskBeforeSendingCrashReports)] = value;
        }

        #endregion Android

        #region Content

        /// <summary>
        ///     How much of MAL's catalogue may be shown. Defaults to Mature (allows suggestive/mild
        ///     titles while hiding explicit 18+ content); Safe is the strict kid-friendly mode.
        /// </summary>
        public static ContentFilterMode ContentFilter
        {
            get => (ContentFilterMode)(int)(ApplicationDataService[nameof(ContentFilter)] ??
                                            (int)ContentFilterMode.Mature);
            set => ApplicationDataService[nameof(ContentFilter)] = (int)value;
        }

        public static bool ContentFilterMigratedV081
        {
            get => (bool)(ApplicationDataService[nameof(ContentFilterMigratedV081)] ?? false);
            set => ApplicationDataService[nameof(ContentFilterMigratedV081)] = value;
        }

        #endregion Content

        #region Appearance

        /// <summary>
        ///     Which header layout the anime/manga details page uses. 0 is the classic hero the app
        ///     has always had; 1..3 are the redesign variants, kept behind the setting so the old
        ///     layout is one choice away.
        /// </summary>
        public static int HeroLayout
        {
            get => (int)(ApplicationDataService[nameof(HeroLayout)] ?? 6);
            set => ApplicationDataService[nameof(HeroLayout)] = value;
        }

        #endregion Appearance

        #region Updates

        public const string CurrentOnboardingVersion = "0.8.2";

        public static string LastOnboardingVersion
        {
            get => ApplicationDataService[nameof(LastOnboardingVersion)] as string;
            set => ApplicationDataService[nameof(LastOnboardingVersion)] = value;
        }

        public static DateTime? LastUpdateCheckUtc
        {
            get
            {
                var val = ApplicationDataService[nameof(LastUpdateCheckUtc)] as string;
                return DateTime.TryParse(val, out var d) ? d : null;
            }
            set => ApplicationDataService[nameof(LastUpdateCheckUtc)] = value?.ToString("o");
        }

        public static string SkippedUpdateVersion
        {
            get => ApplicationDataService[nameof(SkippedUpdateVersion)] as string;
            set => ApplicationDataService[nameof(SkippedUpdateVersion)] = value;
        }

        public static DateTime? SkippedUpdateAtUtc
        {
            get
            {
                var val = ApplicationDataService[nameof(SkippedUpdateAtUtc)] as string;
                return DateTime.TryParse(val, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
            }
            set => ApplicationDataService[nameof(SkippedUpdateAtUtc)] = value?.ToString("o");
        }

        #endregion Updates
    }
}
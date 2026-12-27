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
        public void ResetPerListSorts()
        {
            Settings.ClearPerListSorts();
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
                CoreLog.Warn("SettingsViewModelBase", "MALPLUS reset per-list sorts failed: " + ex.Message);
            }
        }

        public static long SettingsRevision { get; private set; } = 1;
        public static bool ResetDataOnNextAppearance { get; set; }

        public bool HideUnwatchedSpoilers
        {
            get => Settings.HideUnwatchedSpoilers;
            set
            {
                if (Settings.HideUnwatchedSpoilers == value)
                    return;
                Settings.HideUnwatchedSpoilers = value;
                RaisePropertyChanged(() => HideUnwatchedSpoilers);
            }
        }

        public bool ConfirmExitOnBack
        {
            get => Settings.ConfirmExitOnBack;
            set
            {
                if (Settings.ConfirmExitOnBack == value)
                    return;
                Settings.ConfirmExitOnBack = value;
                RaisePropertyChanged(() => ConfirmExitOnBack);
            }
        }

        public static void InvalidateSettings(bool resetData = false, bool refreshTitles = false)
        {
            SettingsRevision++;
            if (resetData)
            {
                ResetDataOnNextAppearance = true;
                try
                {
                    ResourceLocator.AnimeLibraryDataStorage?.Reset();
                    ViewModelLocator.AnimeList?.ResetData();
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("SettingsViewModelBase", "MALPLUS reset data failed: " + ex.Message);
                }
            }

            RefreshAllLoadedCards(refreshTitles);
        }

        public static void RefreshAllLoadedCards(bool refreshTitles = true)
        {
            void Core()
            {
                try
                {
                    var animeListVm = ViewModelLocator.AnimeList;
                    if (animeListVm != null)
                    {
                        if (animeListVm.DisplayedItems != null)
                        {
                            foreach (var item in animeListVm.DisplayedItems)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (animeListVm.AnimeItems != null)
                        {
                            foreach (var item in animeListVm.AnimeItems)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        animeListVm.InvalidatePreviews();
                    }

                    var mangaListVm = ViewModelLocator.MangaList;
                    if (mangaListVm != null)
                    {
                        if (mangaListVm.DisplayedItems != null)
                        {
                            foreach (var item in mangaListVm.DisplayedItems)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (mangaListVm.AnimeItems != null)
                        {
                            foreach (var item in mangaListVm.AnimeItems)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        mangaListVm.InvalidatePreviews();
                    }

                    var storage = ResourceLocator.AnimeLibraryDataStorage;
                    if (storage != null)
                    {
                        if (storage.AllLoadedAnimeItemAbstractions != null)
                        {
                            foreach (var abs in storage.AllLoadedAnimeItemAbstractions)
                                abs?.ViewModel?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (storage.AllLoadedMangaItemAbstractions != null)
                        {
                            foreach (var abs in storage.AllLoadedMangaItemAbstractions)
                                abs?.ViewModel?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (storage.AllLoadedAuthAnimeItems != null)
                        {
                            foreach (var abs in storage.AllLoadedAuthAnimeItems)
                                abs?.ViewModel?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (storage.AllLoadedAuthMangaItems != null)
                        {
                            foreach (var abs in storage.AllLoadedAuthMangaItems)
                                abs?.ViewModel?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (storage.AllLoadedSeasonalAnimeItems != null)
                        {
                            foreach (var abs in storage.AllLoadedSeasonalAnimeItems)
                                abs?.ViewModel?.RefreshCardDisplayProperties(refreshTitles);
                        }
                    }

                    var searchVm = ViewModelLocator.SearchPage;
                    if (searchVm != null)
                    {
                        if (searchVm.AnimeSearchItemViewModels != null)
                        {
                            foreach (var item in searchVm.AnimeSearchItemViewModels)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                        if (searchVm.MangaSearchItemViewModels != null)
                        {
                            foreach (var item in searchVm.MangaSearchItemViewModels)
                                item?.RefreshCardDisplayProperties(refreshTitles);
                        }
                    }
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("SettingsViewModelBase", "MALPLUS RefreshAllLoadedCards failed: " + ex.Message);
                }
            }

            if (ResourceLocator.DispatcherAdapter != null)
                ResourceLocator.DispatcherAdapter.Run(Core);
            else
                Core();
        }

        public bool AutoDescendingSorting
        {
            get => Settings.AutoDescendingSorting;
            set
            {
                Settings.AutoDescendingSorting = value;
                RaisePropertyChanged(() => AutoDescendingSorting);
                InvalidateSettings(resetData: true, refreshTitles: false);
            }
        }

        public bool PullHigherQualityImages
        {
            get => Settings.PullHigherQualityImages;
            set => Settings.PullHigherQualityImages = value;
        }

        public bool HideFilterSelectionFlyout
        {
            get => Settings.HideFilterSelectionFlyout;
            set => Settings.HideFilterSelectionFlyout = value;
        }

        public bool HideViewSelectionFlyout
        {
            get => Settings.HideViewSelectionFlyout;
            set => Settings.HideViewSelectionFlyout = value;
        }

        public bool HideSortingSelectionFlyout
        {
            get => Settings.HideSortingSelectionFlyout;
            set => Settings.HideSortingSelectionFlyout = value;
        }

        public bool HamburgerAnimeFiltersExpanded
        {
            get => Settings.HamburgerAnimeFiltersExpanded;
            set => Settings.HamburgerAnimeFiltersExpanded = value;
        }

        public bool HamburgerMangaFiltersExpanded
        {
            get => Settings.HamburgerMangaFiltersExpanded;
            set => Settings.HamburgerMangaFiltersExpanded = value;
        }

        public bool HamburgerTopCategoriesExpanded
        {
            get => Settings.HamburgerTopCategoriesExpanded;
            set => Settings.HamburgerTopCategoriesExpanded = value;
        }

        public bool AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse
        {
            get => Settings.AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse;
            set => Settings.AnimeListEnsureSelectedItemVisibleAfterOffContentCollapse = value;
        }

        public bool RatePopUpEnable
        {
            get => Settings.RatePopUpEnable;
            set
            {
                Settings.RatePopUpEnable = value;
                RaisePropertyChanged(() => RatePopUpEnable);
            }
        }

        public bool EnableHearthAnimation
        {
            get => Settings.EnableHearthAnimation;
            set => Settings.EnableHearthAnimation = value;
        }

        public int RatePopUpStartupCounter => 30 - Settings.RatePopUpStartupCounter;

        public int AirDayOffset
        {
            get => Settings.AirDayOffset;
            set => Settings.AirDayOffset = value;
        }

        public int AiringNotificationOffset
        {
            get => Settings.AiringNotificationOffset;
            set => Settings.AiringNotificationOffset = value;
        }

        public bool DataSourceAnn
        {
            get => Settings.PrefferedDataSource == DataSource.Ann;
            set
            {
                if (value) Settings.PrefferedDataSource = DataSource.Ann;
            }
        }

        public bool DataSourceHum
        {
            get => Settings.PrefferedDataSource == DataSource.Hummingbird;
            set
            {
                if (value) Settings.PrefferedDataSource = DataSource.Hummingbird;
            }
        }

        public bool DataSourceAnnHum
        {
            get => Settings.PrefferedDataSource == DataSource.AnnHum;
            set
            {
                if (value) Settings.PrefferedDataSource = DataSource.AnnHum;
            }
        }

        public bool SetStartDateOnWatching
        {
            get => Settings.SetStartDateOnWatching;
            set
            {
                if (Settings.SetStartDateOnWatching == value) return;
                Settings.SetStartDateOnWatching = value;
                RaisePropertyChanged(() => SetStartDateOnWatching);
            }
        }

        public bool SetStartDateOnListAdd
        {
            get => Settings.SetStartDateOnListAdd;
            set => Settings.SetStartDateOnListAdd = value;
        }

        public bool SetEndDateOnDropped
        {
            get => Settings.SetEndDateOnDropped;
            set => Settings.SetEndDateOnDropped = value;
        }

        public bool SetEndDateOnCompleted
        {
            get => Settings.SetEndDateOnCompleted;
            set
            {
                if (Settings.SetEndDateOnCompleted == value) return;
                Settings.SetEndDateOnCompleted = value;
                RaisePropertyChanged(() => SetEndDateOnCompleted);
            }
        }

        public bool OverrideValidStartEndDate
        {
            get => Settings.OverrideValidStartEndDate;
            set => Settings.OverrideValidStartEndDate = value;
        }

        public bool HamburgerMenuDefaultPaneState
        {
            get => Settings.HamburgerMenuDefaultPaneState;
            set => Settings.HamburgerMenuDefaultPaneState = value;
        }

        public bool HamburgerHideMangaSection
        {
            get => Settings.HamburgerHideMangaSection;
            set
            {
                Settings.HamburgerHideMangaSection = value;
            }
        }

        public bool DisplayScoreDialogAfterCompletion
        {
            get => Settings.DisplayScoreDialogAfterCompletion;
            set
            {
                if (Settings.DisplayScoreDialogAfterCompletion == value) return;
                Settings.DisplayScoreDialogAfterCompletion = value;
                RaisePropertyChanged(() => DisplayScoreDialogAfterCompletion);
            }
        }

        public bool CalendarIncludeWatching
        {
            get => Settings.CalendarIncludeWatching;
            set
            {
                Settings.CalendarIncludeWatching = value;
                RaisePropertyChanged(() => CalendarIncludeWatching);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool CalendarIncludePlanned
        {
            get => Settings.CalendarIncludePlanned;
            set
            {
                Settings.CalendarIncludePlanned = value;
                RaisePropertyChanged(() => CalendarIncludePlanned);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool CalendarShowAllAiring
        {
            get => Settings.CalendarShowAllAiring;
            set => Settings.CalendarShowAllAiring = value;
        }

        /// <summary>
        ///     Exposed as a string because the settings Entry is text: a bad entry (empty, zero,
        ///     mid-typing) is ignored instead of writing a broken value into the calendar budget.
        /// </summary>
        public string CalendarMaxItems
        {
            get => Settings.CalendarMaxItems.ToString(System.Globalization.CultureInfo.InvariantCulture);
            set
            {
                if (int.TryParse(value, out var parsed) && parsed > 0)
                {
                    Settings.CalendarMaxItems = parsed;
                    RaisePropertyChanged();
                    InvalidateSettings(resetData: false, refreshTitles: false);
                }
                else
                    RaisePropertyChanged();
            }
        }

        /// <summary>
        ///     Zone the calendar buckets weekdays in. Empty follows the device. The airing instants
        ///     are absolute and the countdown never changes, only the day column does.
        /// </summary>
        public string CalendarTimeZoneId
        {
            get => Settings.CalendarTimeZoneId;
            set
            {
                if (Settings.CalendarTimeZoneId == value)
                    return;
                Settings.CalendarTimeZoneId = value;
                CalendarTimeZone.Invalidate();
                RaisePropertyChanged();
                RaisePropertyChanged(() => CalendarTimeZoneIndex);
                RaisePropertyChanged(() => CalendarTimeZoneLabel);
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public IReadOnlyList<CalendarTimeZone.Option> CalendarTimeZoneOptions => CalendarTimeZone.Options;

        public string CalendarTimeZoneLabel => CalendarTimeZone.LabelFor(Settings.CalendarTimeZoneId);

        public int CalendarTimeZoneIndex
        {
            get
            {
                var id = Settings.CalendarTimeZoneId;
                var options = CalendarTimeZone.Options;
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].Id == id)
                        return i;
                }
                return 0;
            }
            set
            {
                var options = CalendarTimeZone.Options;
                if (value < 0 || value >= options.Count)
                    return;
                CalendarTimeZoneId = options[value].Id;
            }
        }
    }
}

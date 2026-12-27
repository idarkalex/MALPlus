using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using MALPlus.Controls;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;

namespace MALPlus.Views;

public partial class SettingsPage : ContentPage
{
    private static readonly (string Title, string Desc)[] ContentFilterOptions = new[]
    {
        ("Safe", "Strict: hides suggestive (ecchi) and explicit (18+) titles"),
        ("Mature", "Default: allows suggestive titles, hides explicit (18+)"),
        ("Unfiltered", "Shows all content, including explicit (18+)")
    };

    // Active hero variants mapped to their enum values.
    private static readonly (HeroLayoutVariant Variant, string Title, string Desc)[] HeroLayoutOptions = new (HeroLayoutVariant Variant, string Title, string Desc)[]
    {
        (HeroLayoutVariant.FramedPoster, "Poster", "Centered cover over a blurred backdrop"),
        (HeroLayoutVariant.TopBanner, "Immersive", "Full width artwork with smooth fade"),
        (HeroLayoutVariant.Compact, "Compact", "Cover on the left with details beside it")
    };

    private static int HeroLayoutValueForTitle(string title)
    {
        for (var i = 0; i < HeroLayoutOptions.Length; i++)
        {
            if (HeroLayoutOptions[i].Title == title)
                return (int)HeroLayoutOptions[i].Variant;
        }
        return -1;
    }

    private static string HeroLayoutTitleForIndex(int index)
    {
        for (var i = 0; i < HeroLayoutOptions.Length; i++)
        {
            if ((int)HeroLayoutOptions[i].Variant == index)
                return HeroLayoutOptions[i].Title;
        }
        return HeroLayoutOptions[0].Title;
    }

    private static readonly (string ShortLabel, string SheetTitle, string SheetDesc)[] LibrarySortDisplayOptions = new[]
    {
        ("Title (A-Z)", "Title (A → Z)", "Alphabetical order by series title"),
        ("Personal score", "Personal score", "Highest personal score first"),
        ("Community score", "Community score", "Highest community mean score first"),
        ("Last updated", "Last updated", "Most recently updated entries first"),
        ("Episodes", "Episodes / Volumes", "Most progress watched or read first"),
        ("Start date", "Start date", "Most recently started series first"),
        ("Completion date", "Completion date", "Most recently completed series first")
    };

    private bool _initialized;
    private bool _updatingNotificationSwitches;
    private SettingsViewModelBase Vm => (SettingsViewModelBase)BindingContext;

    public bool LogOutButtonVisibility => MALPlus.XShared.Utils.Credentials.HasStoredAccount();

    public SettingsPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.Settings;
        if (CalendarMaxItemsEntry != null)
            CalendarMaxItemsEntry.HandlerChanged += (s, e) => FixCalendarMaxItemsEntry();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_initialized)
            NavigateToCategory(SettingsCategory.Hub);
        ThemeService.ThemeChanged += OnThemeChanged;
        if (Vm != null)
            Vm.PropertyChanged += OnVmPropertyChanged;
        OnThemeChanged();
        UpdateAccountHeader();
        UpdateSelectorLabels();
        FixCalendarMaxItemsEntry();
        UpdateCacheCount();
        UpdateDiagnosticsAndVersion();
#if WINDOWS
        if (HeroLayoutDivider != null)
            HeroLayoutDivider.IsVisible = false;
        if (HeroLayoutRow != null)
            HeroLayoutRow.IsVisible = false;
#endif
        if (_initialized) return;
        _initialized = true;
    }

    private void FixCalendarMaxItemsEntry()
    {
#if ANDROID
        try
        {
            if (CalendarMaxItemsEntry?.Handler?.PlatformView is Android.Widget.EditText et)
            {
                et.Background = null;
                et.SetBackgroundColor(Android.Graphics.Color.Transparent);
                et.SetPadding(0, 0, 0, 0);
                et.SetMinimumHeight(0);
                et.Gravity = Android.Views.GravityFlags.Center;
            }
        }
        catch { }
#endif
    }

    private void OnCalendarMaxItemsCompleted(object sender, EventArgs e)
    {
        CalendarMaxItemsEntry?.Unfocus();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        ThemeService.ThemeChanged -= OnThemeChanged;
        if (Vm != null)
            Vm.PropertyChanged -= OnVmPropertyChanged;
        // Force refresh of loaded poster cards, titles and preview snapshots on exit from Settings
        SettingsViewModelBase.RefreshAllLoadedCards(refreshTitles: true);
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(UpdateSelectorLabels);
    }

    private void UpdateSelectorLabels()
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;

            // 1. Theme
            if (ThemeValueLabel != null)
            {
                var idx = vm.AppThemeIndex;
                ThemeValueLabel.Text = (idx >= 0 && idx < vm.AppThemeOptions.Count)
                    ? vm.AppThemeOptions[idx]
                    : "Midnight Blue";
            }

            bool isGrid = vm.PosterListLayoutModeIndex == 0;

            // 2. Score chip on posters (applies in grid and detailed list alike)
            if (ScoreChipValueLabel != null)
            {
                var idx = vm.PosterScoreDisplayIndex;
                ScoreChipValueLabel.Text = idx switch
                {
                    0 => "Community score",
                    1 => "Personal score",
                    2 => "Hidden",
                    3 => "Both",
                    _ => "Community score"
                };
            }

            if (CountdownGranularityValueLabel != null)
            {
                CountdownGranularityValueLabel.Text = vm.AirCountdownGranularityIndex switch
                {
                    1 => "Days & hours",
                    2 => "D · H · M",
                    _ => "Compact"
                };
            }

            if (PosterZoomValueLabel != null)
            {
                // Labels only: on Windows the 1.25 factor is the 100% default,
                // so the same physical steps read 60/80/100/120 (Android: 75/100/125/150).
                var zoom = MALPlus.XShared.Utils.Settings.PosterGridZoom;
                var zoomPct = MALPlus.Controls.AnimePosterGrid.PosterZoomDisplayPercent(zoom);
                PosterZoomValueLabel.Text =
                    Math.Abs(zoom - MALPlus.Controls.AnimePosterGrid.DefaultPosterZoom) < 0.01
                        ? $"{zoomPct}% (default)"
                        : $"{zoomPct}%";
            }

            // Library list layout
            if (ListLayoutModeValueLabel != null)
            {
                ListLayoutModeValueLabel.Text = vm.PosterListLayoutModeOptions[
                    Math.Clamp(vm.PosterListLayoutModeIndex, 0, vm.PosterListLayoutModeOptions.Length - 1)];
            }

            ApplyGridRestriction(GridColumnsRow, isGrid);
            ApplyGridRestriction(GridSpacingRow, isGrid);
            ApplyGridRestriction(TitleBelowRow, isGrid);
            // Score chip is NOT grid-restricted: it applies in list modes too
            // (the detailed-list cards bind the same settings-driven props).
            ApplyGridRestriction(QuickStepModeRow, isGrid);

            // Quick +/- buttons on posters
            if (QuickStepModeValueLabel != null)
            {
                QuickStepModeValueLabel.Text = vm.PosterQuickStepModeIndex switch
                {
                    1 => "+ large only",
                    2 => "+ large / - small",
                    3 => "+ and - equal",
                    _ => "Off"
                };
            }

            // Grid columns
            if (GridColumnsValueLabel != null)
            {
                var idx = vm.GridColumnsIndex;
                GridColumnsValueLabel.Text = idx switch
                {
                    1 => "2 columns",
                    2 => "3 columns",
                    3 => "4 columns",
                    4 => "5 columns",
                    _ => "Auto"
                };
            }

            // Poster grid spacing
            if (PosterGridSpacingValueLabel != null)
            {
                var idx = vm.PosterGridSpacingIndex;
                PosterGridSpacingValueLabel.Text = idx switch
                {
                    1 => "2 dp",
                    2 => "4 dp",
                    3 => "8 dp",
                    4 => "12 dp",
                    _ => "Seamless (0 dp)"
                };
            }

            // 3. Default start page
            if (StartPageValueLabel != null)
            {
                StartPageValueLabel.Text = vm.StartPageOption ?? "Anime list";
            }

            // 4. Content rating filter
            if (ContentFilterValueLabel != null)
            {
                var idx = vm.ContentFilterIndex;
                ContentFilterValueLabel.Text = (idx >= 0 && idx < ContentFilterOptions.Length)
                    ? ContentFilterOptions[idx].Title
                    : "Mature";
            }

            // 4b. Hero layout
            if (HeroLayoutValueLabel != null)
            {
                var idx = vm.HeroLayoutIndex;
                HeroLayoutValueLabel.Text = HeroLayoutTitleForIndex(idx);
            }

            // 5. Start week on
            if (WeekStartValueLabel != null)
            {
                var idx = vm.CalendarWeekStartIndex;
                WeekStartValueLabel.Text = (idx >= 0 && idx < vm.CalendarWeekStartOptions.Count)
                    ? vm.CalendarWeekStartOptions[idx]
                    : "Sunday";
            }

            // 6. Default library sort
            if (LibrarySortValueLabel != null)
            {
                var idx = vm.LibrarySortIndex;
                LibrarySortValueLabel.Text = (idx >= 0 && idx < LibrarySortDisplayOptions.Length)
                    ? LibrarySortDisplayOptions[idx].ShortLabel
                    : "Title (A-Z)";
            }

            // 6. Broadcast time zone
            if (TimeZoneValueLabel != null)
            {
                var options = vm.CalendarTimeZoneOptions;
                var idx = vm.CalendarTimeZoneIndex;
                TimeZoneValueLabel.Text = (idx >= 0 && idx < options.Count)
                    ? (options[idx].ShortLabel ?? options[idx].Label)
                    : "System default";
            }

            // 7. Share button duration
            if (ShareDurationValueLabel != null)
            {
                ShareDurationValueLabel.Text = $"{vm.ShareTimerDuration} seconds";
            }

            // 8. Notifications
            if (NotificationsRefreshValueLabel != null)
            {
                var mins = vm.NotificationsRefreshTime;
                NotificationsRefreshValueLabel.Text = mins >= 60 && mins % 60 == 0
                    ? $"{mins / 60} h"
                    : $"{mins} min";
            }
            if (AiringOffsetValueLabel != null)
            {
                var hrs = vm.AiringNotificationOffset;
                AiringOffsetValueLabel.Text = hrs <= 0 ? "At air time" : $"{hrs}h before";
            }
            _updatingNotificationSwitches = true;
            try
            {
                var types = vm.EnabledNotificationTypes;
                if (NotifAiringSwitch != null)
                    NotifAiringSwitch.IsToggled = (types & MALPlus.Models.Enums.MalNotificationsTypes.NowAiring) != 0;
                if (NotifMessagesSwitch != null)
                    NotifMessagesSwitch.IsToggled = (types & MALPlus.Models.Enums.MalNotificationsTypes.Messages) != 0;
                if (NotifForumSwitch != null)
                    NotifForumSwitch.IsToggled = (types & (MALPlus.Models.Enums.MalNotificationsTypes.ForumQuoute | MALPlus.Models.Enums.MalNotificationsTypes.UserMentions | MALPlus.Models.Enums.MalNotificationsTypes.WatchedTopics | MALPlus.Models.Enums.MalNotificationsTypes.WatchedTopic)) != 0;
                if (NotifSocialSwitch != null)
                    NotifSocialSwitch.IsToggled = (types & (MALPlus.Models.Enums.MalNotificationsTypes.FriendRequest | MALPlus.Models.Enums.MalNotificationsTypes.FriendRequestAcceptDeny | MALPlus.Models.Enums.MalNotificationsTypes.ProfileComment)) != 0;
            }
            finally
            {
                _updatingNotificationSwitches = false;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS UpdateSelectorLabels failed: " + ex.Message);
        }
    }

    private async void OnPickThemeClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.AppThemeIndex;
            var newIndex = await Services.ThemeService.PickThemeAsync(current);
            if (newIndex.HasValue && newIndex.Value != current)
            {
                vm.AppThemeIndex = newIndex.Value;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickThemeClicked failed: " + ex.Message);
        }
    }

    private async void OnPickScoreChipClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.PosterScoreDisplayIndex;
            var rows = vm.PosterScoreDisplayOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Score chip on posters",
                "Display community rating, personal rating, or hide score chip", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.PosterScoreDisplayOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.PosterScoreDisplayIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickScoreChipClicked failed: " + ex.Message);
        }
    }

    private async void OnPickCountdownGranularityClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.AirCountdownGranularityIndex;
            var rows = vm.AirCountdownGranularityOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Countdown timer format",
                "Choose how detailed the airing countdown appears", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.AirCountdownGranularityOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.AirCountdownGranularityIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickCountdownGranularityClicked failed: " + ex.Message);
        }
    }

    private async void OnPickPosterZoomClicked(object sender, EventArgs e)
    {
        try
        {
            // Same steps the desktop wheel / Ctrl+wheel zoom snaps to. The
            // labels are relative to the platform default (Windows: 1.25 =
            // 100%, so 60/80/100/120; Android: 1.0 = 100%).
            var values = new[] { 0.75, 1.0, 1.25, 1.5 };
            var options = values.Select(v =>
                $"{MALPlus.Controls.AnimePosterGrid.PosterZoomDisplayPercent(v)}%" +
                (Math.Abs(v - MALPlus.Controls.AnimePosterGrid.DefaultPosterZoom) < 0.01 ? " (default)" : "")
            ).ToArray();
            var current = MALPlus.XShared.Utils.Settings.PosterGridZoom;
            var rows = options.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: Math.Abs(values[idx] - current) < 0.01 ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Poster zoom",
                "Poster size in library grids. On desktop you can also use Ctrl + mouse wheel or Ctrl + / - over a list", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(options, picked);
            if (newIndex >= 0)
            {
                MALPlus.XShared.Utils.Settings.PosterGridZoom = values[newIndex];
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickPosterZoomClicked failed: " + ex.Message);
        }
    }

    private static void ApplyGridRestriction(VisualElement row, bool isGrid)
    {
        if (row == null) return;
        row.IsEnabled = isGrid;
        row.Opacity = isGrid ? 1.0 : 0.45;
    }

    private async void OnPickListLayoutModeClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.PosterListLayoutModeIndex;
            var rows = vm.PosterListLayoutModeOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Library list layout",
                "Choose between Poster Grid or Detailed List for Anime & Manga lists", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.PosterListLayoutModeOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.PosterListLayoutModeIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickListLayoutModeClicked failed: " + ex.Message);
        }
    }

    private async void OnPickQuickStepModeClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.PosterQuickStepModeIndex;
            var rows = vm.PosterQuickStepModeOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Quick +/- buttons on posters",
                "Choose whether and how + / - episode buttons appear on library posters", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.PosterQuickStepModeOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.PosterQuickStepModeIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickQuickStepModeClicked failed: " + ex.Message);
        }
    }

    private async void OnPickGridColumnsClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.GridColumnsIndex;
            var rows = vm.GridColumnsOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Grid columns",
                "Number of poster columns displayed in anime and manga grids", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.GridColumnsOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.GridColumnsIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickGridColumnsClicked failed: " + ex.Message);
        }
    }

    private async void OnPickPosterGridSpacingClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.PosterGridSpacingIndex;
            var rows = vm.PosterGridSpacingOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Poster grid spacing",
                "Empty gap between poster covers in grids", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = Array.IndexOf(vm.PosterGridSpacingOptions, picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.PosterGridSpacingIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickPosterGridSpacingClicked failed: " + ex.Message);
        }
    }

    private async void OnPickLibrarySortClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.LibrarySortIndex;
            var rows = LibrarySortDisplayOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt.SheetTitle, null, description: opt.SheetDesc, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Default library sort",
                "Choose the default ordering for your anime and manga lists", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = -1;
            for (int i = 0; i < LibrarySortDisplayOptions.Length; i++)
            {
                if (LibrarySortDisplayOptions[i].SheetTitle == picked)
                {
                    newIndex = i;
                    break;
                }
            }
            if (newIndex >= 0 && newIndex != current)
            {
                vm.LibrarySortIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickLibrarySortClicked failed: " + ex.Message);
        }
    }

    private async void OnResetPerListSortsClicked(object sender, EventArgs e)
    {
        try
        {
            var confirmed = await OptionsSheetHost.ConfirmAsync("Reset per-list sorts",
                "Reset custom sorting for all individual status lists to the default library sort?", "Reset", destructive: true);
            if (!confirmed) return;
            MALPlus.XShared.Utils.Settings.ClearPerListSorts();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnResetPerListSortsClicked failed: " + ex.Message);
        }
    }

    private async void OnPickStartPageClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.StartPageOption;
            var rows = vm.StartPageOptions.Select(opt =>
                new OptionsSheetItem(opt, null, value: opt == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Default start page",
                "Screen opened automatically when launching the app", rows);
            if (string.IsNullOrEmpty(picked)) return;
            if (picked != current)
            {
                vm.StartPageOption = picked;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickStartPageClicked failed: " + ex.Message);
        }
    }

    private async void OnPickContentFilterClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.ContentFilterIndex;
            var rows = ContentFilterOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt.Title, null, description: opt.Desc, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Content rating filter",
                "Filter suggestive or explicit content across search and discovery", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = -1;
            for (int i = 0; i < ContentFilterOptions.Length; i++)
            {
                if (ContentFilterOptions[i].Title == picked)
                {
                    newIndex = i;
                    break;
                }
            }
            if (newIndex >= 0 && newIndex != current)
            {
                vm.ContentFilterIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickContentFilterClicked failed: " + ex.Message);
        }
    }

    private async void OnPickHeroLayoutClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = (int)HeroLayout.Current;
            var rows = HeroLayoutOptions.Select(opt =>
                new OptionsSheetItem(opt.Title, null, description: opt.Desc, value: (int)opt.Variant == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Hero layout",
                "Anime & Manga details header", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = HeroLayoutValueForTitle(picked);
            if (newIndex >= 0 && newIndex != vm.HeroLayoutIndex)
            {
                vm.HeroLayoutIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickHeroLayoutClicked failed: " + ex.Message);
        }
    }

    private async void OnPickCalendarWeekStartClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.CalendarWeekStartIndex;
            var rows = vm.CalendarWeekStartOptions.Select((opt, idx) =>
                new OptionsSheetItem(opt, null, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Start week on",
                "First day column shown in the weekly calendar", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = vm.CalendarWeekStartOptions.ToList().IndexOf(picked);
            if (newIndex >= 0 && newIndex != current)
            {
                vm.CalendarWeekStartIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickCalendarWeekStartClicked failed: " + ex.Message);
        }
    }

    private async void OnPickCalendarTimeZoneClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var options = vm.CalendarTimeZoneOptions;
            var current = vm.CalendarTimeZoneIndex;
            var rows = options.Select((opt, idx) =>
                new OptionsSheetItem(opt.Label, null, description: opt.Subtitle, value: idx == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Broadcast time zone",
                "Select a time zone to align weekly broadcast days", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var newIndex = -1;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Label == picked)
                {
                    newIndex = i;
                    break;
                }
            }
            if (newIndex >= 0 && newIndex != current)
            {
                vm.CalendarTimeZoneIndex = newIndex;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickCalendarTimeZoneClicked failed: " + ex.Message);
        }
    }

    private static readonly int[] ShareDurationOptions = { 10, 15, 20, 30 };

    private async void OnPickShareDurationClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var current = vm.ShareTimerDuration;
            var rows = ShareDurationOptions.Select(d =>
                new OptionsSheetItem($"{d} seconds", null, value: d == current ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Share button duration",
                "How long the floating share button stays on screen", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var match = ShareDurationOptions.FirstOrDefault(d => $"{d} seconds" == picked);
            if (match > 0)
            {
                vm.ShareTimerDuration = match;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnPickShareDurationClicked failed: " + ex.Message);
        }
    }

    private void OnResetShareTemplatesClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            vm.ResetShareTemplatesToDefault();
            UpdateSelectorLabels();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnResetShareTemplatesClicked failed: " + ex.Message);
        }
    }

    private async void OnOpenVisualSetupClicked(object sender, EventArgs e)
    {
        try
        {
            await WelcomeSetupPage.PresentAsync(fromSettings: true);
            UpdateSelectorLabels();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS OnOpenVisualSetupClicked failed: " + ex.Message);
        }
    }

    private void OnThemeChanged()
    {
        UpdateSelectorLabels();
        RefreshSwitchColors();
    }

    private void RefreshSwitchColors()
    {
        try
        {
            var accent = ThemeService.CurrentAccent;
            foreach (var element in this.GetVisualTreeDescendants())
            {
                if (element is Switch sw)
                {
                    sw.OnColor = accent;
                    sw.ThumbColor = Colors.White;
                }
            }
        }
        catch { }
    }

    private void UpdateDiagnosticsAndVersion()
    {
        Task.Run(() =>
        {
            try
            {
                var summary = AppLog.GetLogSizeSummary();
                var version = $"MAL+ v{AppInfo.VersionString} (Build {AppInfo.BuildString})";
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (LogSizeLabel != null)
                        LogSizeLabel.Text = summary;
                    if (VersionLabel != null)
                        VersionLabel.Text = $"v{AppInfo.VersionString}";
                    if (DetailVersionLabel != null)
                        DetailVersionLabel.Text = version;
                });
            }
            catch { }
        });
    }

    private void UpdateCacheCount()
    {
        Task.Run(() =>
        {
            try
            {
                var cache = MALPlus.XShared.ViewModels.ResourceLocator.DataCacheService as MALPlus.Services.MauiDataCache;
                var files = cache?.CountCachedFiles() ?? 0;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (CacheCountLabel != null)
                    {
                        CacheCountLabel.Text = files > 0
                            ? $"{files} files cached"
                            : "No cached files yet";
                    }
                });
            }
            catch { }
        });
    }

    private void UpdateAccountHeader()
    {
        if (AccountNameLabel == null)
            return;
        var name = MALPlus.XShared.Utils.Credentials.UserName;
        AccountNameLabel.Text = string.IsNullOrWhiteSpace(name)
            ? "Not signed in"
            : $"Signed in as {name}";
        if (LogOutButton != null)
            LogOutButton.IsVisible = LogOutButtonVisibility;
    }

    private async void OnLogOutClicked(object sender, EventArgs e)
    {
        try
        {
            var ok = await OptionsSheetHost.ConfirmAsync("Sign out",
                "You will need to sign in again, and the forums, clubs and wall will stay unavailable until then.",
                "Sign out", destructive: true);
            if (!ok)
                return;

            ViewModelLocator.LogIn.LogOutCommand.Execute(null);
            MALPlus.XShared.Comm.Query.RefreshClientAuthHeader();
            UpdateAccountHeader();
            if (MALPlus.XShared.Utils.Credentials.Authenticated)
                await Shell.Current.GoToAsync("login");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS logout failed: " + ex.GetType().Name);
        }
    }

    private async void OnClearCachesClicked(object sender, EventArgs e)
    {
        try
        {
            var ok = await OptionsSheetHost.ConfirmAsync("Clear caches",
                "This will remove all locally cached data and force a fresh fetch on the next open.",
                "Clear", destructive: true);
            if (!ok) return;

            try
            {
                await ResourceLocator.DataCacheService.ClearApiRelatedCache();
            }
            catch { }

            SettingsViewModelBase.InvalidateSettings(resetData: true, refreshTitles: true);
            UpdateCacheCount();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS clear caches failed: " + ex.Message);
        }
    }

    private async void OnExportLogsClicked(object sender, EventArgs e)
    {
        try
        {
            var success = await AppLog.ExportDiagnosticsAsync();
            if (!success)
            {
                await OptionsSheetHost.ConfirmAsync("Diagnostics", "Could not generate diagnostic export.", "OK");
            }
        }
        catch (Exception ex)
        {
            await OptionsSheetHost.ConfirmAsync("Diagnostics", $"Error: {ex.Message}", "OK");
        }
    }

    private async void OnExportBackupClicked(object sender, EventArgs e)
    {
        try
        {
            var json = AppBackupService.ExportToJson();
            var path = Path.Combine(FileSystem.CacheDirectory, $"malplus_backup_{DateTime.Now:yyyyMMdd_HHmmss}.json");
            await File.WriteAllTextAsync(path, json);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "MAL+ backup",
                File = new ShareFile(path)
            });
        }
        catch (Exception ex)
        {
            await OptionsSheetHost.ConfirmAsync("Backup", $"Error: {ex.Message}", "OK");
        }
    }

    private async void OnImportBackupClicked(object sender, EventArgs e)
    {
        try
        {
            var ok = await OptionsSheetHost.ConfirmAsync("Import backup",
                "This replaces your current settings and marked episodes with the ones in the file. Sign-in is kept as it is. Continue?",
                "Import", destructive: true, cancelLabel: "Cancel");
            if (!ok)
                return;

            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select MAL+ backup",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.Android, new[] { "application/json", "text/plain" } },
                    { DevicePlatform.WinUI, new[] { "*.json" } },
                    { DevicePlatform.iOS, new[] { "public.json" } },
                })
            });
            if (result == null)
                return;

            using var stream = await result.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var json = await reader.ReadToEndAsync();

            if (AppBackupService.TryImportFromJson(json, out var error, out var applied))
                await OptionsSheetHost.ConfirmAsync("Backup", $"Backup imported ({applied} settings). Restart the app to apply everything.", "OK");
            else
                await OptionsSheetHost.ConfirmAsync("Backup", error ?? "Could not import that file.", "OK");
        }
        catch (Exception ex)
        {
            await OptionsSheetHost.ConfirmAsync("Backup", $"Error: {ex.Message}", "OK");
        }
    }

    private async void OnClearLogsClicked(object sender, EventArgs e)
    {
        try
        {
            var ok = await OptionsSheetHost.ConfirmAsync("Clear logs",
                "Do you want to delete all local diagnostic logs from this device?",
                "Clear", destructive: true, cancelLabel: "Cancel");
            if (!ok)
                return;

            AppLog.ClearLogs();
            UpdateDiagnosticsAndVersion();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "MALPLUS clear logs failed: " + ex.Message);
        }
    }

    private async void OnCheckUpdatesClicked(object sender, EventArgs e)
    {
        await AppUpdateService.CheckManualUpdateAsync();
    }

    private async void OnViewChangelogClicked(object sender, EventArgs e)
    {
        await AppUpdateService.ShowCurrentChangelogAsync();
    }

    // About & Support lives in More on mobile; on Windows (no More page) the
    // same section is shown in this hub instead, so these handlers exist here too.
    private async void OnGitHubStarClicked(object sender, EventArgs e)
    {
        await MALPlus.Services.GitHubStarService.OpenGitHubForStarAsync();
    }

    private async void OnGitHubIssuesClicked(object sender, EventArgs e)
    {
        await MALPlus.Services.GitHubStarService.OpenGitHubIssuesAsync();
    }

    private async void OnSendFeedbackClicked(object sender, EventArgs e)
    {
        await MALPlus.Services.GitHubStarService.SendFeedbackAsync();
    }

    private async void OnDonateClicked(object sender, EventArgs e)
    {
        try
        {
            await Launcher.OpenAsync(new Uri("https://ko-fi.com/idarkalex"));
        }
        catch { }
    }

    #region Category Navigation (Option 1 Subcategories)

    public enum SettingsCategory
    {
        Hub,
        Appearance,
        Posters,
        Library,
        Calendar,
        Sharing,
        Data,
        Notifications
    }

    private SettingsCategory _currentCategory = SettingsCategory.Hub;

    public void NavigateToCategory(SettingsCategory category)
    {
        _currentCategory = category;

        if (category == SettingsCategory.Hub)
        {
            DetailViewContainer.IsVisible = false;
            HubViewContainer.IsVisible = true;
            HubScrollView.ScrollToAsync(0, 0, false);
            return;
        }

        HubViewContainer.IsVisible = false;
        DetailViewContainer.IsVisible = true;

        CategoryAppearanceContent.IsVisible = category == SettingsCategory.Appearance;
        CategoryPostersContent.IsVisible = category == SettingsCategory.Posters;
        CategoryLibraryContent.IsVisible = category == SettingsCategory.Library;
        CategoryCalendarContent.IsVisible = category == SettingsCategory.Calendar;
        CategorySharingContent.IsVisible = category == SettingsCategory.Sharing;
        CategoryDataContent.IsVisible = category == SettingsCategory.Data;
        CategoryNotificationsContent.IsVisible = category == SettingsCategory.Notifications;

        switch (category)
        {
            case SettingsCategory.Appearance:
                DetailHeader.Title = "Appearance & Display";
                DetailHeader.Subtitle = "Theme, details hero, start page, content filter";
                break;
            case SettingsCategory.Posters:
                DetailHeader.Title = "Library View & Posters";
                DetailHeader.Subtitle = DeviceInfo.Platform == DevicePlatform.WinUI
                    ? "List layout, spacing, score chip & badges"
                    : "List layout, columns, spacing, score chip & badges";
                break;
            case SettingsCategory.Library:
                DetailHeader.Title = "Library & Tracking";
                DetailHeader.Subtitle = "List sort, per-list ordering, auto-dates";
                break;
            case SettingsCategory.Calendar:
                DetailHeader.Title = "Broadcast Calendar";
                DetailHeader.Subtitle = "Time zone, week start, day filters and limits";
                break;
            case SettingsCategory.Sharing:
                DetailHeader.Title = "Sharing & Social";
                DetailHeader.Subtitle = "Floating share button, post templates";
                break;
            case SettingsCategory.Data:
                DetailHeader.Title = "Data & Storage";
                DetailHeader.Subtitle = "Clear caches, local logs, updates";
                break;
            case SettingsCategory.Notifications:
                DetailHeader.Title = "Notifications & Alerts";
                DetailHeader.Subtitle = "Background checks, airing alerts, refresh interval";
                break;
        }

        DetailScrollView.ScrollToAsync(0, 0, false);
    }

    private void OnCategoryAppearanceTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Appearance);
    private void OnCategoryPostersTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Posters);
    private void OnCategoryLibraryTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Library);
    private void OnCategoryCalendarTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Calendar);
    private void OnCategorySharingTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Sharing);
    private void OnCategoryDataTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Data);
    private void OnCategoryNotificationsTapped(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Notifications);

    private async void OnEnableNotificationsToggled(object sender, ToggledEventArgs e)
    {
        if (!_initialized || _updatingNotificationSwitches || !e.Value)
            return;
        try
        {
            var mgr = ResourceLocator.NotificationsTaskManager;
            if (mgr != null)
                await mgr.EnsureNotificationPermissionAsync();
        }
        catch { }
    }

    private async void OnCheckNotificationsNowClicked(object sender, EventArgs e)
    {
        var vm = Vm;
        if (vm == null || !vm.IsCallNotificationsButtonEnabled)
            return;

        vm.IsCallNotificationsButtonEnabled = false;
        try
        {
            var mgr = ResourceLocator.NotificationsTaskManager;
            if (mgr == null)
                return;

            var granted = await mgr.EnsureNotificationPermissionAsync();
            if (!granted)
            {
                ResourceLocator.SnackbarProvider?.ShowText("Notification permission denied");
                return;
            }

            var count = await mgr.RunNotificationsCheckNowAsync(true);
            ResourceLocator.SnackbarProvider?.ShowText(
                count > 0 ? $"Found {count} new notification(s)" : "No new notifications");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "OnCheckNotificationsNowClicked failed: " + ex.Message);
        }
        finally
        {
            await Task.Delay(3000);
            vm.IsCallNotificationsButtonEnabled = true;
        }
    }

    private async void OnSendTestNotificationClicked(object sender, EventArgs e)
    {
        try
        {
            var mgr = ResourceLocator.NotificationsTaskManager;
            if (mgr == null)
                return;

            var granted = await mgr.EnsureNotificationPermissionAsync();
            if (!granted)
            {
                ResourceLocator.SnackbarProvider?.ShowText("Notification permission denied");
                return;
            }

            var storage = ResourceLocator.AnimeLibraryDataStorage;
            var sample = storage?.AllLoadedAuthAnimeItems?
                .FirstOrDefault(x => x != null && x.MyStatus == MALPlus.Models.Enums.AnimeStatus.Watching);

            var malId = sample?.Id ?? 52991;
            var title = sample?.Title ?? "Sousou no Frieren";
            var ep = sample != null ? sample.MyEpisodes + 1 : 12;
            var img = sample?.ImgUrl ?? "https://cdn.myanimelist.net/images/anime/1015/138006l.jpg";

            mgr.ShowAlerts(new[]
            {
                new MALPlus.Adapters.NotificationAlert
                {
                    Key = "test_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Title = title,
                    Body = $"Episode {ep} is out now! (Test notification)",
                    DeepLink = $"malplus://animedetails?id={malId}&manga=false",
                    ImageUrl = img,
                    Type = MALPlus.Models.Enums.MalNotificationsTypes.NowAiring,
                    MalId = malId,
                    Episode = ep
                }
            });
            ResourceLocator.SnackbarProvider?.ShowText("Test notification sent");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "OnSendTestNotificationClicked failed: " + ex.Message);
        }
    }

    private async void OnPickNotificationsRefreshTimeClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var options = new (int Minutes, string Label)[]
            {
                (15, "15 minutes"),
                (30, "30 minutes"),
                (60, "1 hour"),
                (120, "2 hours"),
                (360, "6 hours"),
                (720, "12 hours")
            };
            var rows = options.Select(o =>
                new OptionsSheetItem(o.Label, null, value: vm.NotificationsRefreshTime == o.Minutes ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Refresh interval", "How often background checks run", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var match = options.FirstOrDefault(o => o.Label == picked);
            if (match.Minutes > 0 && match.Minutes != vm.NotificationsRefreshTime)
            {
                vm.NotificationsRefreshTime = match.Minutes;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "OnPickNotificationsRefreshTimeClicked failed: " + ex.Message);
        }
    }

    private async void OnPickAiringOffsetClicked(object sender, EventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;
            var options = new (int Hours, string Label)[]
            {
                (0, "At air time"),
                (1, "1 hour before"),
                (2, "2 hours before"),
                (6, "6 hours before")
            };
            var rows = options.Select(o =>
                new OptionsSheetItem(o.Label, null, value: vm.AiringNotificationOffset == o.Hours ? "✓" : null)
            ).ToList();
            var picked = await OptionsSheetHost.PickAsync("Airing alert lead time", "Notify ahead of scheduled broadcast time", rows);
            if (string.IsNullOrEmpty(picked)) return;
            var match = options.FirstOrDefault(o => o.Label == picked);
            if (match.Label == picked && match.Hours != vm.AiringNotificationOffset)
            {
                vm.AiringNotificationOffset = match.Hours;
                UpdateSelectorLabels();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Settings", "OnPickAiringOffsetClicked failed: " + ex.Message);
        }
    }

    private void OnNotificationTypeSwitchToggled(object sender, ToggledEventArgs e)
    {
        if (_updatingNotificationSwitches)
            return;
        var vm = Vm;
        if (vm == null)
            return;

        var types = vm.EnabledNotificationTypes;
        void SetFlag(MALPlus.Models.Enums.MalNotificationsTypes flag, bool on)
        {
            if (on) types |= flag;
            else types &= ~flag;
        }

        if (sender == NotifAiringSwitch)
            SetFlag(MALPlus.Models.Enums.MalNotificationsTypes.NowAiring, e.Value);
        else if (sender == NotifMessagesSwitch)
            SetFlag(MALPlus.Models.Enums.MalNotificationsTypes.Messages, e.Value);
        else if (sender == NotifForumSwitch)
            SetFlag(MALPlus.Models.Enums.MalNotificationsTypes.ForumQuoute | MALPlus.Models.Enums.MalNotificationsTypes.UserMentions | MALPlus.Models.Enums.MalNotificationsTypes.WatchedTopics | MALPlus.Models.Enums.MalNotificationsTypes.WatchedTopic, e.Value);
        else if (sender == NotifSocialSwitch)
            SetFlag(MALPlus.Models.Enums.MalNotificationsTypes.FriendRequest | MALPlus.Models.Enums.MalNotificationsTypes.FriendRequestAcceptDeny | MALPlus.Models.Enums.MalNotificationsTypes.ProfileComment, e.Value);

        vm.EnabledNotificationTypes = types;
    }

    private void OnBackToHubClicked(object sender, EventArgs e) => NavigateToCategory(SettingsCategory.Hub);

    protected override bool OnBackButtonPressed()
    {
        if (_currentCategory != SettingsCategory.Hub)
        {
            NavigateToCategory(SettingsCategory.Hub);
            return true;
        }
        return base.OnBackButtonPressed();
    }

    #endregion
}

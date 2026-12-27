using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MALPlus.Views;

public partial class WelcomeSetupPage : ContentPage
{
    private sealed record PreviewAnimeSample(
        string EnglishTitle,
        string RomajiTitle,
        string BundledPosterResource,
        string Format,
        string CommunityScore,
        string PersonalScore,
        string Season,
        string StatusShort,
        Color StatusColor,
        string Progress,
        string AiredBadge,
        string Countdown,
        string Tags = null);

    private static readonly PreviewAnimeSample[] Samples =
    {
        new("Frieren: Beyond Journey's End", "Sousou no Frieren",
            "res://MALPlus.Resources.Raw.welcome_poster_0.jpg",
            "TV", "9.2", "10", "Fall 23",
            "W", Color.FromArgb("#4ADE80"), "18/28", null, null, "fantasy, adventure"),
        new("Solo Leveling", "Ore dake Level Up na Ken",
            "res://MALPlus.Resources.Raw.welcome_poster_1.jpg",
            "TV", "8.3", "9", "Win 24",
            "W", Color.FromArgb("#4ADE80"), "8/12", "EP 10/12", "2D", "action, fantasy"),
        new("Your Name.", "Kimi no Na wa.",
            "res://MALPlus.Resources.Raw.welcome_poster_2.jpg",
            "Movie", "8.8", "9", "Sum 16",
            "C", Color.FromArgb("#60A5FA"), "1/1", null, null),
        new("The Apothecary Diaries", "Kusuriya no Hitorigoto",
            "res://MALPlus.Resources.Raw.welcome_poster_3.jpg",
            "TV", "8.9", "8", "Fall 23",
            "W", Color.FromArgb("#4ADE80"), "12/24", "EP 20/24", "5D"),
        new("Dandadan", "Dandadan",
            "res://MALPlus.Resources.Raw.welcome_poster_4.jpg",
            "ONA", "8.6", "9", "Fall 24",
            "P", Color.FromArgb("#FFFFFF"), "0/12", "EP 6/12", "Airing"),
        new("Attack on Titan", "Shingeki no Kyojin",
            "res://MALPlus.Resources.Raw.welcome_poster_5.jpg",
            "TV", "8.6", "10", "Spr 13",
            "C", Color.FromArgb("#60A5FA"), "25/25", null, null),
        new("Steins;Gate", "Steins;Gate",
            "res://MALPlus.Resources.Raw.welcome_poster_6.jpg",
            "TV", "9.1", "10", "Spr 11",
            "C", Color.FromArgb("#60A5FA"), "24/24", null, null),
        new("Chainsaw Man", "Chainsaw Man",
            "res://MALPlus.Resources.Raw.welcome_poster_7.jpg",
            "TV", "8.4", "9", "Fall 22",
            "W", Color.FromArgb("#4ADE80"), "9/12", null, null),
        new("Spy x Family", "Spy x Family",
            "res://MALPlus.Resources.Raw.welcome_poster_8.jpg",
            "TV", "8.4", "8", "Spr 22",
            "W", Color.FromArgb("#4ADE80"), "6/12", "EP 9/12", "4D"),
        new("Demon Slayer", "Kimetsu no Yaiba",
            "res://MALPlus.Resources.Raw.welcome_poster_9.jpg",
            "TV", "8.4", "9", "Spr 19",
            "C", Color.FromArgb("#60A5FA"), "26/26", null, null)
    };

    private static TaskCompletionSource<bool> _pendingSession;
    private static bool _nextFromSettings;
    private static readonly object SessionLock = new();

    private readonly List<AnimePosterCard> _previewCards = new();
    private readonly bool _fromSettings;
    private bool _finished;

    // Every control on this page writes straight into Settings (live
    // preview), so leaving via back would silently keep changes the user
    // may not have meant to save. When opened from Settings we snapshot
    // the lot on entry and offer to discard on back if anything moved;
    // "Apply & Save" keeps the live-applied values as today.
    private static readonly string[] VisualSettingPropertyNames =
    {
        "AppThemeIndex", "HeroLayoutIndex", "PosterListLayoutModeIndex",
        "GridColumnsIndex", "PosterGridSpacingIndex", "PosterScoreDisplayIndex",
        "PosterQuickStepModeIndex", "StartPageOption", "RoundedPosters",
        "PosterTitleBelow", "ShowFormatTag", "DisplaySeasonWithType",
        "ShowAiredEpisodes", "ShowAiringCountdown", "AirCountdownGranularityIndex", "ShowPosterTags",
        "ShowPosterNotes", "ShowPosterProgressBar", "PreferEnglishTitles",
    };
    private readonly Dictionary<string, object> _visualSnapshot = new Dictionary<string, object>();
    private bool _snapshotTaken;

    // Fictive MAL id for the detailed-list preview sample, outside the real
    // MAL range so preview-only airing seeds can never collide with an entry.
    private const int DetailedPreviewSampleMalId = 900001;

    // Cached detailed preview card + sample VM. Rebuilding them per settings
    // change flashed the poster black while it re-decoded; reusing them only
    // needs the VM's display properties re-raised (see BuildDetailedPreviewRow).
    private AnimeDetailedListCard _detailedPreviewCard;
    private AnimeItemViewModel _detailedPreviewVm;
    private PreviewAnimeSample _detailedPreviewSample;
    private bool _detailedPreviewEnglish;
    private double _lastGridHostWidth = -1;

    private SettingsViewModelBase Vm => BindingContext as SettingsViewModelBase;

    public WelcomeSetupPage()
    {
        _fromSettings = _nextFromSettings;
        _nextFromSettings = false;
        InitializeComponent();
        BindingContext = ViewModelLocator.Settings;
#if WINDOWS
        if (HeroSectionHeader != null)
            HeroSectionHeader.IsVisible = false;
        if (HeroCardsGrid != null)
            HeroCardsGrid.IsVisible = false;
#else
        LoadHeroPreviewArt();
#endif
        BuildPreviewCards();
        UpdateHeaderCopy();
        RefreshAllVisualState();
    }

    private void LoadHeroPreviewArt()
    {
        try
        {
            var src = ImageSource.FromResource("MALPlus.Resources.Raw.welcome_poster_0.jpg", typeof(WelcomeSetupPage).Assembly);
            if (HeroPreviewImg0Bg != null) HeroPreviewImg0Bg.Source = src;
            if (HeroPreviewImg0 != null) HeroPreviewImg0.Source = src;
            if (HeroPreviewImg1 != null) HeroPreviewImg1.Source = src;
            if (HeroPreviewImg2 != null) HeroPreviewImg2.Source = src;
        }
        catch { }
    }

    /// <summary>
    ///     Presents the interactive visual setup wizard and resolves when the user completes or skips it.
    /// </summary>
    public static async Task PresentAsync(bool fromSettings = false)
    {
        if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
        {
            AppLog.Warn("WelcomeSetup", "MALPLUS WelcomeSetup skipped: user is not logged in");
            return;
        }

        TaskCompletionSource<bool> tcs;
        lock (SessionLock)
        {
            if (_pendingSession != null && !_pendingSession.Task.IsCompleted)
            {
                tcs = _pendingSession;
            }
            else
            {
                _nextFromSettings = fromSettings;
                tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingSession = tcs;
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        if (Shell.Current != null)
                            await Shell.Current.GoToAsync("welcomesetup");
                        else
                            tcs.TrySetResult(false);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("WelcomeSetup", "MALPLUS WelcomeSetup nav failed: " + ex.Message);
                        tcs.TrySetResult(false);
                    }
                });
            }
        }

        await tcs.Task;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_finished)
        {
            _finished = false;
            _snapshotTaken = false;
            _visualSnapshot.Clear();
        }
        CaptureVisualSnapshot();
        ThemeService.ThemeChanged += RefreshAllVisualState;
        RefreshAllVisualState();
    }

    private void CaptureVisualSnapshot()
    {
        if (!_fromSettings || _snapshotTaken || Vm == null)
            return;
        _visualSnapshot.Clear();
        foreach (var name in VisualSettingPropertyNames)
        {
            var prop = Vm.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop == null || !prop.CanRead)
                continue;
            try
            {
                _visualSnapshot[name] = prop.GetValue(Vm);
            }
            catch { }
        }
        _snapshotTaken = _visualSnapshot.Count > 0;
    }

    private bool IsVisualSettingsDirty()
    {
        if (!_snapshotTaken || Vm == null)
            return false;
        foreach (var kv in _visualSnapshot)
        {
            var prop = Vm.GetType().GetProperty(kv.Key, BindingFlags.Public | BindingFlags.Instance);
            if (prop == null)
                continue;
            try
            {
                if (!Equals(prop.GetValue(Vm), kv.Value))
                    return true;
            }
            catch { }
        }
        return false;
    }

    private void RestoreVisualSnapshot()
    {
        if (Vm == null)
            return;
        foreach (var kv in _visualSnapshot)
        {
            var prop = Vm.GetType().GetProperty(kv.Key, BindingFlags.Public | BindingFlags.Instance);
            if (prop == null || !prop.CanWrite)
                continue;
            try
            {
                prop.SetValue(Vm, kv.Value);
            }
            catch { }
        }
    }

    private async Task ConfirmDiscardVisualChangesAsync()
    {
        var discard = await OptionsSheetHost.ConfirmAsync("Discard changes?",
            "Your visual changes since you opened Visual Setup will be reverted.",
            "Discard", destructive: true, cancelLabel: "Keep editing");
        if (!discard)
            return;
        RestoreVisualSnapshot();
        RefreshAllVisualState();
        await CompleteSetupAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        ThemeService.ThemeChanged -= RefreshAllVisualState;
        if (ResourceLocator.AiringInfoProvider is MALPlus.XShared.BL.AiringInfoProvider airingProvider)
            airingProvider.UnregisterPreviewNextEpisode(DetailedPreviewSampleMalId);
        lock (SessionLock)
        {
            _pendingSession?.TrySetResult(true);
            _pendingSession = null;
        }
    }

    protected override bool OnBackButtonPressed()
    {
        if (_fromSettings && IsVisualSettingsDirty())
        {
            _ = ConfirmDiscardVisualChangesAsync();
            return true;
        }
        _ = CompleteSetupAsync();
        return true;
    }

    private void UpdateHeaderCopy()
    {
        if (SkipButton != null)
            SkipButton.IsVisible = !_fromSettings;

        if (_fromSettings)
        {
            if (ApplyButton != null)
                ApplyButton.Text = "Apply & Save";
        }
        else
        {
            if (ApplyButton != null)
                ApplyButton.Text = "Apply & Continue";
        }
    }

    private void BuildPreviewCards()
    {
        _previewCards.Clear();
        for (int i = 0; i < Samples.Length; i++)
        {
            var card = new AnimePosterCard
            {
                PosterUrl = Samples[i].BundledPosterResource,
                TitleOverlay = true,
                BadgeVisible = true,
                QuickStepPreview = true,
                InputTransparent = true,
                IsStandalone = true,
            };
            _previewCards.Add(card);
        }
    }

    private void OnPreviewGridHostSizeChanged(object sender, EventArgs e)
    {
        var width = PreviewGridHost?.Width ?? 0;
        if (width <= 0 || Math.Abs(width - _lastGridHostWidth) < 1)
            return;
        _lastGridHostWidth = width;
        LayoutPreviewGrid();
    }

    private int ResolvePreviewColumns(double availableWidth = -1)
    {
        if (DeviceInfo.Platform != DevicePlatform.WinUI)
        {
            var cols = Settings.GridColumns;
            if (cols >= 2 && cols <= 5)
                return cols;
        }

        double hostW = availableWidth > 0
            ? availableWidth
            : (PreviewGridHost?.Width > 0 ? PreviewGridHost.Width : Width - 32);
        if (hostW <= 0)
            hostW = DeviceDisplay.MainDisplayInfo.Width / DeviceDisplay.MainDisplayInfo.Density;

        if (hostW < 520d)
            return 3;
        if (hostW < 700d)
            return 4;

        const double targetCardWidth = 128d;
        var calculated = (int)Math.Round(hostW / targetCardWidth);
        return Math.Clamp(calculated, 3, Math.Min(5, Samples.Length));
    }

    private void LayoutPreviewGrid()
    {
        if (PreviewGridHost == null)
            return;

        var availableW = PreviewGridHost.Width;
        if (availableW <= 0)
            availableW = Math.Max(280, Width - 32);

        int cols = ResolvePreviewColumns(availableW);
        double spacing = Settings.PosterGridSpacingDp;
        double sidePadding = spacing > 0 ? Math.Min(spacing, 12d) : 0d;
        double gridWidth = Math.Max(180, availableW - sidePadding * 2);

        double cardWidth = Math.Floor((gridWidth - spacing * (cols - 1)) / cols);
        double maxTotalH = DeviceInfo.Platform == DevicePlatform.WinUI ? 156d : 168d;
        var titleFooter = Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cardWidth) : 0d;
        double maxPosterH = Math.Max(88d, maxTotalH - titleFooter);
        double cardHeight = Math.Round(cardWidth * 1.42);
        if (cardHeight > maxPosterH)
        {
            cardHeight = maxPosterH;
            cardWidth = Math.Floor(cardHeight / 1.42);
            titleFooter = Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cardWidth) : 0d;
        }
        else if (cardHeight < 88d)
        {
            cardHeight = 88d;
        }

        var totalCardHeight = cardHeight + titleFooter;

        // Detach any existing preview cards from the previous Grid before building a fresh one
        // so WinUI never throws 0xc000027b ("element is already the child of another element").
        foreach (var existingChild in PreviewGridHost.Children)
        {
            if (existingChild is Layout existingLayout)
                existingLayout.Children.Clear();
        }
        PreviewGridHost.Children.Clear();

        // Build a fresh Grid inside PreviewGridHost each time so WinUI never reuses stale
        // ColumnDefinitions/RowDefinitions measure caches when switching between presets.
        var freshGrid = new Grid
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };

        if (Settings.PosterListLayoutMode == 1)
        {
            // One full-height row, not two squished ones: the definitive detailed
            // card has a 136dp floor (88dp poster column, title, chips row, tag
            // row, action row, progress strip), so anything shorter misrepresents
            // the list it is supposed to preview.
            // The card carries its own 12dp side margins, like in the list.
            var rowWidth = Math.Min(Math.Max(220d, availableW), 464d);
            var rowHeight = 152d;
            var listTotalH = rowHeight;
            freshGrid.WidthRequest = rowWidth;
            freshGrid.HeightRequest = listTotalH;
            freshGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = rowWidth });
            freshGrid.ColumnSpacing = 0;
            freshGrid.RowSpacing = 0;

            for (int r = 0; r < 1 && r < Samples.Length; r++)
            {
                freshGrid.RowDefinitions.Add(new RowDefinition { Height = rowHeight });
                // Solo Leveling (index 1) carries aired-episode and countdown
                // data, so its air chip responds to those toggles in the
                // preview; a finished series would leave them looking inert.
                var sample = Samples.Length > 1 ? Samples[1] : Samples[r];
                var rowView = BuildDetailedPreviewRow(sample, rowHeight);
                Grid.SetRow(rowView, r);
                Grid.SetColumn(rowView, 0);
                freshGrid.Children.Add(rowView);
            }

            PreviewGridHost.HeightRequest = listTotalH;
            PreviewGridHost.Children.Add(freshGrid);
            UpdateMiniChrome();
            return;
        }

        // Reuse the preview cards built once in the constructor. Recreating them
        // on every settings change re-decoded each bundled poster from scratch,
        // which read as the posters flashing black next to the chips that just
        // changed. The detach loop at the top of this method already unparents
        // the cards from the previous grid, so they can be re-added as-is; their
        // size requests below are rewritten for the new layout.
        if (_previewCards.Count == 0)
            BuildPreviewCards();
        UpdatePreviewCardMetadata();

        int shownCols = Math.Min(cols, _previewCards.Count);
        var gridW = shownCols * cardWidth + Math.Max(0, shownCols - 1) * spacing;
        freshGrid.WidthRequest = gridW;
        freshGrid.HeightRequest = totalCardHeight;
        freshGrid.ColumnSpacing = spacing;
        freshGrid.RowSpacing = 0;
        freshGrid.RowDefinitions.Add(new RowDefinition { Height = totalCardHeight });

        for (int c = 0; c < shownCols; c++)
        {
            freshGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = cardWidth });
            var card = _previewCards[c];
            card.WidthRequest = cardWidth;
            card.HeightRequest = totalCardHeight;
            Grid.SetRow(card, 0);
            Grid.SetColumn(card, c);
            freshGrid.Children.Add(card);
        }

        PreviewGridHost.HeightRequest = totalCardHeight;
        PreviewGridHost.Children.Add(freshGrid);

        UpdateMiniChrome();
    }

    // Mirrors AnimeDetailedListCard (the definitive detailed list) element by
    // element: 88dp poster column with left-rounded corners, title, one chips
    // row (format / scores / air tag), tag row, borderless status selector and
    // horizontal segmented stepper at the same height, and the progress strip
    // flush across the bottom. Colours come from the active palette, like the
    // card's DynamicResources do.
    // Mirrors AnimeDetailedListCard (the definitive detailed list) element by
    // element: 88dp poster column with left-rounded corners, title, one chips
    // row (format / scores / air tag), tag row, borderless status selector and
    // horizontal segmented stepper at the same height, and the progress strip
    // flush across the bottom. Colours come from the active palette, like the
    // card's DynamicResources do.
    // The preview IS the definitive detailed list card, bound to a sample
    // view model built like a real library entry. Hand-rebuilding the layout
    // kept drifting out of alignment with AnimeDetailedListCard (poster
    // column, chips row, tag row, status selector + segmented stepper heights,
    // progress strip), so the preview now instantiates the very control the
    // list renders: same XAML, same DynamicResource colours, same code-behind
    // (stepper enable/disable, progress strip from ShowPosterProgressBar).

    // A sample airing entry, so the aired/countdown chips render and the
    // Visual Setup toggles visibly activate/deactivate them in preview.
    // Called on every detailed-preview build (creation and cache reuse):
    // OnDisappearing unregisters the provider episode, so a reused cached
    // VM must be re-seeded or its EP text disappears while "2D" remains.
    private void SeedDetailedPreviewAiring(AnimeItemViewModel vm, PreviewAnimeSample s)
    {
        if (string.IsNullOrEmpty(s.AiredBadge) && string.IsNullOrEmpty(s.Countdown))
            return;
        vm.Airing = true;
        if (!string.IsNullOrEmpty(s.Countdown))
            vm.TimeTillNextAirCache = s.Countdown;
        var airedText = (s.AiredBadge ?? string.Empty).TrimStart('E', 'P', ' ');
        if (int.TryParse(airedText.Split('/')[0], out int airedEp) && airedEp > 0 &&
            ResourceLocator.AiringInfoProvider is MALPlus.XShared.BL.AiringInfoProvider provider)
        {
            provider.RegisterPreviewNextEpisode(DetailedPreviewSampleMalId, airedEp + 1);
        }
    }

    private View BuildDetailedPreviewRow(PreviewAnimeSample s, double rowHeight)
    {
        var english = Settings.PreferEnglishTitles;

        if (_detailedPreviewCard != null && _detailedPreviewVm != null &&
            ReferenceEquals(_detailedPreviewSample, s) && _detailedPreviewEnglish == english)
        {
            // Same card, same VM, same decoded poster: just re-raise the
            // settings-driven display properties (format/air tags, scores).
            // The airing seed must be re-applied too: OnDisappearing removes
            // the provider registration, and a cached VM would otherwise keep
            // its countdown string but lose the aired-episode number.
            SeedDetailedPreviewAiring(_detailedPreviewVm, s);
            _detailedPreviewVm.RefreshCardDisplayProperties(false);
            return _detailedPreviewCard;
        }

        int watched = 0, total = 0;
        if (!string.IsNullOrEmpty(s.Progress))
        {
            var parts = s.Progress.Split('/');
            if (parts.Length == 2)
            {
                int.TryParse(parts[0], out watched);
                int.TryParse(parts[1], out total);
            }
        }
        float community = 0f;
        if (!string.IsNullOrEmpty(s.CommunityScore))
        {
            float.TryParse(s.CommunityScore, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out community);
        }
        int personal = 0;
        if (!string.IsNullOrEmpty(s.PersonalScore))
            int.TryParse(s.PersonalScore, out personal);

        var entry = new MALPlus.Models.Models.Library.AnimeLibraryItemData
        {
            Id = DetailedPreviewSampleMalId,
            MalId = DetailedPreviewSampleMalId,
            Title = english ? s.EnglishTitle : s.RomajiTitle,
            AlternateTitle = english ? s.RomajiTitle : s.EnglishTitle,
            ImgUrl = s.BundledPosterResource,
            Type = (int)(s.Format == "Movie"
                ? MALPlus.Models.Enums.AnimeType.Movie
                : s.Format == "ONA"
                    ? MALPlus.Models.Enums.AnimeType.ONA
                    : MALPlus.Models.Enums.AnimeType.TV),
            MyStatus = s.StatusShort == "C"
                ? MALPlus.Models.Enums.AnimeStatus.Completed
                : MALPlus.Models.Enums.AnimeStatus.Watching,
            MyScore = personal,
            GlobalScore = community,
            MyEpisodes = watched,
            AllEpisodes = total,
            Notes = s.Tags ?? string.Empty,
            Comment = s.Tags ?? string.Empty,
            IsRewatching = false
        };

        var abstraction = new AnimeItemAbstraction(true, entry);
        var vm = abstraction.ViewModel;

        // A sample entry is "on the list" whether or not a session exists yet
        // (onboarding previews before login), where the VM would otherwise
        // disable both stepper halves. The card reads these on bind.
        vm.IncrementEpsVisibility = total == 0 || watched < total;
        vm.DecrementEpsVisibility = watched > 0;

        SeedDetailedPreviewAiring(vm, s);

        var card = new AnimeDetailedListCard
        {
            IsStandalone = true,
            PosterUrl = s.BundledPosterResource,
            InputTransparent = true,
            BindingContext = vm
        };
        _detailedPreviewCard = card;
        _detailedPreviewVm = vm;
        _detailedPreviewSample = s;
        _detailedPreviewEnglish = english;
        return card;
    }

    private void UpdatePreviewCardMetadata()
    {
        var english = Settings.PreferEnglishTitles;
        var showFormat = Settings.ShowFormatTag;
        var showSeason = Settings.DisplaySeasonWithType;
        var showAired = Settings.ShowAiredEpisodes;
        var showCountdown = Settings.ShowAiringCountdown;
        var scoreMode = Settings.PosterScoreDisplay; // 0=Community, 1=Personal, 2=Hidden

        for (int i = 0; i < _previewCards.Count && i < Samples.Length; i++)
        {
            var s = Samples[i];
            var card = _previewCards[i];
            card.Title = english ? s.EnglishTitle : s.RomajiTitle;
            card.TypeTag = showFormat ? s.Format : string.Empty;
            card.ScoreTag = (scoreMode == 0 || scoreMode == 3) ? s.CommunityScore : string.Empty;
            card.PersonalScoreTag = (scoreMode == 1 || scoreMode == 3) ? s.PersonalScore : string.Empty;
            card.SeasonTag = showSeason ? s.Season : string.Empty;
            card.BadgeAccent = s.StatusShort;
            card.BadgeAccentColor = s.StatusColor;
            card.BadgeMain = s.Progress;
            card.BadgeExtra = string.Empty;
            card.IndicatorsVisible = Settings.ShowPosterTags || Settings.ShowPosterNotes;
            card.TagsPresent = i == 0 || i == 3;
            card.NotePresent = i == 0 || i == 1;
            card.PreviewProgressFraction = ResolveSampleProgressFraction(s);

            // Mirror AnimeItemViewModel.BottomAirTag: bottom-right red pill combining
            // aired episode count and/or broadcast countdown according to settings.
            var epText = showAired && !string.IsNullOrEmpty(s.AiredBadge) ? s.AiredBadge : null;
            string countdownText = null;
            if (showCountdown && !string.IsNullOrEmpty(s.Countdown))
            {
                var sampleNow = DateTime.UtcNow;
                var sampleAir = sampleNow.AddDays(2).AddHours(5).AddMinutes(30);
                countdownText = AirTimeUtils.FormatAirCountdown(sampleAir, sampleNow, Settings.AirCountdownGranularity);
            }
            if (!string.IsNullOrEmpty(epText) && !string.IsNullOrEmpty(countdownText))
                card.BottomAirTag = $"{epText} · {countdownText}";
            else if (!string.IsNullOrEmpty(epText))
                card.BottomAirTag = epText;
            else if (!string.IsNullOrEmpty(countdownText))
                card.BottomAirTag = countdownText;
            else
                card.BottomAirTag = string.Empty;
        }
    }

    private static double ResolveSampleProgressFraction(PreviewAnimeSample s)
    {
        if (s.StatusShort != "W" || string.IsNullOrEmpty(s.Progress))
            return 0d;

        var parts = s.Progress.Split('/');
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out int watched) &&
            int.TryParse(parts[1], out int total) &&
            total > 0 && watched > 0 && watched < total)
        {
            return Math.Min(1.0, (double)watched / total);
        }

        return 0d;
    }

    // The implicit style's DynamicResource accent alone stopped reaching the
    // Android switch handler after a theme change (track stayed the default
    // Material blue), so re-apply the live accent to every switch here, like
    // SettingsPage.RefreshSwitchColors does. Runs on every refresh, including
    // theme changes routed through RefreshAllVisualState.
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

    private void RefreshAllVisualState()
    {
        try
        {
            UpdateThemeSelectionCards();
            UpdateOptionChips();
            UpdateMiniChrome();
            RefreshSwitchColors();
            UpdatePreviewCardMetadata();
            LayoutPreviewGrid();
        }
        catch (Exception ex)
        {
            AppLog.Warn("WelcomeSetup", "MALPLUS WelcomeSetup refresh failed: " + ex.Message);
        }
    }

    private void UpdateThemeSelectionCards()
    {
        var theme = Settings.AppTheme;
        var quickThemeIds = new[] { 0, 1, 2, 4 };
        var cards = new[] { ThemeCard0, ThemeCard1, ThemeCard2, ThemeCard3 };
        var accent = ThemeService.CurrentAccent;
        var normalBorder = ThemeService.CurrentBorder;

        bool matchedQuick = false;
        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i] == null) continue;
            bool selected = quickThemeIds[i] == theme;
            if (selected) matchedQuick = true;
            cards[i].Stroke = new SolidColorBrush(selected ? accent : normalBorder);
            cards[i].StrokeThickness = selected ? 2.0 : 1.0;
        }

        if (MoreThemesButton != null && MoreThemesLabel != null)
        {
            MoreThemesButton.Stroke = new SolidColorBrush(matchedQuick ? normalBorder : accent);
            MoreThemesButton.StrokeThickness = matchedQuick ? 1.0 : 1.5;
            MoreThemesLabel.Text = matchedQuick
                ? $"All {ThemeService.Palettes.Count} themes ▾"
                : $"{ThemeService.CurrentPalette.Name} ▾";
        }

        var presetCards = new[] { PresetCard0, PresetCard1, PresetCard2 };
        int activePreset = -1;
        if (Settings.PosterListLayoutMode == 1)
            activePreset = 2; // List View
        else if (Settings.RoundedPosters && Settings.PosterTitleBelow && Settings.PosterGridSpacingDp > 0)
            activePreset = 0; // Modern View
        else if (!Settings.RoundedPosters && !Settings.PosterTitleBelow && Settings.PosterGridSpacingDp == 0)
            activePreset = 1; // Compact View

        for (int i = 0; i < presetCards.Length; i++)
        {
            if (presetCards[i] == null) continue;
            bool selected = i == activePreset;
            presetCards[i].Stroke = new SolidColorBrush(selected ? accent : normalBorder);
            presetCards[i].StrokeThickness = selected ? 2.0 : 1.0;
        }

        var currentHero = HeroLayout.Current;
        var heroCards = new[]
        {
            (Card: HeroCard0, Variant: HeroLayoutVariant.FramedPoster),
            (Card: HeroCard1, Variant: HeroLayoutVariant.TopBanner),
            (Card: HeroCard2, Variant: HeroLayoutVariant.Compact)
        };
        foreach (var (card, variant) in heroCards)
        {
            if (card == null) continue;
            bool selected = variant == currentHero;
            card.Stroke = new SolidColorBrush(selected ? accent : normalBorder);
            card.StrokeThickness = selected ? 2.0 : 1.0;
        }
    }

    private void UpdateOptionChips()
    {
        var vm = Vm;
        if (vm == null) return;

        bool isGrid = vm.PosterListLayoutModeIndex == 0;
        if (GridFineTuneCard != null)
            GridFineTuneCard.IsVisible = isGrid;
        if (DetailedListInfoCard != null)
            DetailedListInfoCard.IsVisible = !isGrid;
        // Score chip mode applies in detailed list too (the card's score
        // bindings follow PosterScoreDisplay), so the row stays visible.
        if (ScoreChipRow != null)
            ScoreChipRow.IsVisible = true;
        if (ScoreChipDivider != null)
            ScoreChipDivider.IsVisible = true;
        if (QuickStepRow != null)
            QuickStepRow.IsVisible = isGrid;
        if (QuickStepDivider != null)
            QuickStepDivider.IsVisible = isGrid;

        var colChips = new[] { ColChip0, ColChip1, ColChip2, ColChip3, ColChip4 };
        for (int i = 0; i < colChips.Length; i++)
            ApplyChipVisual(colChips[i], i == vm.GridColumnsIndex);

        var spaceChips = new[] { SpaceChip0, SpaceChip1, SpaceChip2, SpaceChip3, SpaceChip4 };
        for (int i = 0; i < spaceChips.Length; i++)
            ApplyChipVisual(spaceChips[i], i == vm.PosterGridSpacingIndex);

        var activeScoreMode = vm.PosterScoreDisplayIndex;
        var scoreChips = new[] { ScoreChip0, ScoreChip1, ScoreChip2, ScoreChip3 };
        for (int i = 0; i < scoreChips.Length; i++)
            ApplyChipVisual(scoreChips[i], i == activeScoreMode);

        var quickStepChips = new[] { QuickStepChip0, QuickStepChip1, QuickStepChip2, QuickStepChip3 };
        for (int i = 0; i < quickStepChips.Length; i++)
            ApplyChipVisual(quickStepChips[i], i == vm.PosterQuickStepModeIndex);

        var startNames = new[] { "Discover", "Anime list", "Manga list" };
        var startChips = new[] { StartChip0, StartChip1, StartChip2 };
        for (int i = 0; i < startChips.Length; i++)
            ApplyChipVisual(startChips[i], string.Equals(vm.StartPageOption, startNames[i], StringComparison.OrdinalIgnoreCase));

        var countdownChips = new[] { CountdownChip0, CountdownChip1, CountdownChip2 };
        var countdownEnabled = vm.ShowAiringCountdown;
        if (CountdownFormatSection != null)
        {
            CountdownFormatSection.IsEnabled = countdownEnabled;
            CountdownFormatSection.Opacity = countdownEnabled ? 1.0 : 0.4;
        }
        for (int i = 0; i < countdownChips.Length; i++)
        {
            if (countdownChips[i] != null)
                countdownChips[i].IsEnabled = countdownEnabled;
            ApplyChipVisual(countdownChips[i], vm.AirCountdownGranularityIndex == i);
        }
    }

    private static void ApplyChipVisual(Button btn, bool active)
    {
        if (btn == null) return;
        TabChipHelper.ApplyStyle(btn, active);
        btn.HeightRequest = 32;
        btn.Padding = new Thickness(12, 0);
        btn.FontSize = 12;
    }

    private void UpdateMiniChrome()
    {
    }

    private void OnPresetCardTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is string s && int.TryParse(s, out int preset) && Vm != null)
        {
            switch (preset)
            {
                case 0: // Modern View
                    Vm.PosterListLayoutModeIndex = 0;
                    Vm.RoundedPosters = true;
                    Vm.PosterTitleBelow = true;
                    Vm.PosterGridSpacingIndex = 3; // 8 dp
                    Vm.PosterQuickStepModeIndex = 1; // + large
                    break;
                case 1: // Compact View
                    Vm.PosterListLayoutModeIndex = 0;
                    Vm.RoundedPosters = false;
                    Vm.PosterTitleBelow = false;
                    Vm.PosterGridSpacingIndex = 0; // 0 dp
                    break;
                case 2: // List View
                    Vm.PosterListLayoutModeIndex = 1;
                    break;
            }
            if (RoundedPostersSwitch != null)
                RoundedPostersSwitch.IsToggled = Vm.RoundedPosters;
            if (TitleBelowSwitch != null)
                TitleBelowSwitch.IsToggled = Vm.PosterTitleBelow;
            RefreshAllVisualState();
        }
    }

    private void OnThemeCardTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is string s && int.TryParse(s, out int idx) && Vm != null)
        {
            Vm.AppThemeIndex = idx;
            RefreshAllVisualState();
        }
    }

    private async void OnMoreThemesTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (Vm == null) return;
            var picked = await ThemeService.PickThemeAsync(Vm.AppThemeIndex);
            if (picked.HasValue && picked.Value != Vm.AppThemeIndex)
            {
                Vm.AppThemeIndex = picked.Value;
                RefreshAllVisualState();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("WelcomeSetup", "MALPLUS OnMoreThemesTapped failed: " + ex.Message);
        }
    }

    private void OnHeroCardTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is string s && int.TryParse(s, out int variantInt) && Vm != null)
        {
            Vm.HeroLayoutIndex = variantInt;
            RefreshAllVisualState();
        }
    }

    private void OnColumnsChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string s && int.TryParse(s, out int idx) && Vm != null)
        {
            Vm.GridColumnsIndex = idx;
            RefreshAllVisualState();
        }
    }

    private void OnSpacingChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string s && int.TryParse(s, out int idx) && Vm != null)
        {
            Vm.PosterGridSpacingIndex = idx;
            RefreshAllVisualState();
        }
    }

    private void OnScoreChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string s && int.TryParse(s, out int idx) && Vm != null)
        {
            Vm.PosterScoreDisplayIndex = idx;
            RefreshAllVisualState();
        }
    }

    private void OnQuickStepChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string s && int.TryParse(s, out int idx) && Vm != null)
        {
            Vm.PosterQuickStepModeIndex = idx;
            RefreshAllVisualState();
        }
    }

    private void OnCountdownGranularityChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string raw && int.TryParse(raw, out var idx) && Vm != null)
        {
            Vm.AirCountdownGranularityIndex = idx;
            RefreshAllVisualState();
        }
    }

    private void OnStartPageChipClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string opt && Vm != null)
        {
            Vm.StartPageOption = opt;
            RefreshAllVisualState();
        }
    }

    private void OnOptionToggled(object sender, ToggledEventArgs e)
    {
        RefreshAllVisualState();
    }

    private void OnResetDefaultsClicked(object sender, EventArgs e)
    {
        var vm = Vm;
        if (vm == null) return;

        vm.AppThemeIndex = 0; // Midnight Blue
        vm.HeroLayoutIndex = (int)HeroLayoutVariant.TopBanner; // Edge-to-edge
        vm.PosterListLayoutModeIndex = 0; // Grid
        vm.GridColumnsIndex = 0; // Auto
        vm.PosterGridSpacingIndex = 3; // 8 dp (Modern View default)
        vm.RoundedPosters = true;
        vm.PosterTitleBelow = true;
        vm.PosterScoreDisplayIndex = 0; // Community
        vm.PosterQuickStepModeIndex = 1; // + large
        vm.ShowFormatTag = true;
        vm.DisplaySeasonWithType = false;
        vm.ShowAiredEpisodes = false;
        vm.ShowAiringCountdown = true;
        vm.AirCountdownGranularityIndex = 0;
        vm.ShowPosterTags = false;
        vm.ShowPosterNotes = false;
        vm.ShowPosterProgressBar = true;
        vm.PreferEnglishTitles = false;
        vm.StartPageOption = "Discover";

        if (RoundedPostersSwitch != null)
            RoundedPostersSwitch.IsToggled = true;
        if (TitleBelowSwitch != null)
            TitleBelowSwitch.IsToggled = true;
        if (FormatTagSwitch != null)
            FormatTagSwitch.IsToggled = true;
        if (AiredEpisodesSwitch != null)
            AiredEpisodesSwitch.IsToggled = false;
        if (AiringCountdownSwitch != null)
            AiringCountdownSwitch.IsToggled = true;
        if (PosterProgressBarSwitch != null)
            PosterProgressBarSwitch.IsToggled = true;
        if (PreferEnglishSwitch != null)
            PreferEnglishSwitch.IsToggled = false;
        RefreshAllVisualState();
    }

    private async void OnSkipClicked(object sender, EventArgs e)
    {
        await CompleteSetupAsync();
    }

    private async void OnApplyClicked(object sender, EventArgs e)
    {
        await CompleteSetupAsync();
    }

    private async Task CompleteSetupAsync()
    {
        if (_finished)
            return;
        _finished = true;

        try
        {
            Settings.LastOnboardingVersion = Settings.CurrentOnboardingVersion;
            SettingsViewModelBase.RefreshAllLoadedCards(refreshTitles: true);

            if (Shell.Current?.Navigation != null && Shell.Current.Navigation.NavigationStack.Count > 1)
                await Shell.Current.Navigation.PopAsync(false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("WelcomeSetup", "MALPLUS WelcomeSetup close failed: " + ex.Message);
        }
        finally
        {
            lock (SessionLock)
            {
                _pendingSession?.TrySetResult(true);
            }
        }
    }
}

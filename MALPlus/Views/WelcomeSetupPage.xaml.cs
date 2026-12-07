using System;
using System.Collections.Generic;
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
        string Countdown);

    private static readonly PreviewAnimeSample[] Samples =
    {
        new("Frieren: Beyond Journey's End", "Sousou no Frieren",
            "res://MALPlus.Resources.Raw.welcome_poster_0.jpg",
            "TV", "9.2", "10", "Fall 23",
            "W", Color.FromArgb("#4ADE80"), "18/28", null, null),
        new("Solo Leveling", "Ore dake Level Up na Ken",
            "res://MALPlus.Resources.Raw.welcome_poster_1.jpg",
            "TV", "8.3", "9", "Win 24",
            "W", Color.FromArgb("#4ADE80"), "8/12", "EP 10/12", "2D"),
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
    private double _lastGridHostWidth = -1;
    private int _lastLayoutCols = -1;
    private double _lastLayoutSpacing = -1;
    private double _lastCardWidth = -1;
    private double _lastCardHeight = -1;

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
        ThemeService.ThemeChanged += RefreshAllVisualState;
        RefreshAllVisualState();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        ThemeService.ThemeChanged -= RefreshAllVisualState;
        lock (SessionLock)
        {
            _pendingSession?.TrySetResult(true);
            _pendingSession = null;
        }
    }

    protected override bool OnBackButtonPressed()
    {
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
            var rowWidth = Math.Min(Math.Max(220d, availableW - 24d), 440d);
            var rowHeight = Math.Min(76d, Math.Max(64d, (maxTotalH - 8d) / 2d));
            var listTotalH = rowHeight * 2 + 8d;
            freshGrid.WidthRequest = rowWidth;
            freshGrid.HeightRequest = listTotalH;
            freshGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = rowWidth });
            freshGrid.ColumnSpacing = 0;
            freshGrid.RowSpacing = 8;

            for (int r = 0; r < 2 && r < Samples.Length; r++)
            {
                freshGrid.RowDefinitions.Add(new RowDefinition { Height = rowHeight });
                var rowView = BuildDetailedPreviewRow(Samples[r], rowHeight);
                Grid.SetRow(rowView, r);
                Grid.SetColumn(rowView, 0);
                freshGrid.Children.Add(rowView);
            }

            PreviewGridHost.HeightRequest = listTotalH;
            PreviewGridHost.Children.Add(freshGrid);
            UpdateMiniChrome();
            return;
        }

        // Rebuild the 5 preview cards whenever laying out the grid so WinUI never keeps
        // stale measure/CornerRadius state from a previous preset (e.g. Modern -> Compact).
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

    private View BuildDetailedPreviewRow(PreviewAnimeSample s, double rowHeight)
    {
        var english = Settings.PreferEnglishTitles;
        var thumbW = Math.Round(rowHeight * 0.70d);
        var thumb = new Border
        {
            WidthRequest = thumbW,
            Padding = 0,
            StrokeThickness = 0,
            VerticalOptions = LayoutOptions.Fill,
            HorizontalOptions = LayoutOptions.Fill,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(10, 0, 10, 0) },
            Content = new Image
            {
                Source = ImageSource.FromResource(s.BundledPosterResource.Substring("res://".Length), typeof(WelcomeSetupPage).Assembly),
                Aspect = Aspect.AspectFill
            }
        };

        var titleLabel = new Label
        {
            Padding = new Thickness(8, 6, 8, 2),
            Text = english ? s.EnglishTitle : s.RomajiTitle,
            FontFamily = "InterBold",
            FontSize = 11,
            TextColor = Colors.White,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };

        var chips = new HorizontalStackLayout { Spacing = 4 };
        if (!string.IsNullOrEmpty(s.Format))
            chips.Children.Add(new PosterChip { Text = s.Format, ChipFontSize = 8, Padding = new Thickness(5, 1) });
        if (!string.IsNullOrEmpty(s.CommunityScore) || !string.IsNullOrEmpty(s.PersonalScore))
        {
            var scoreStack = new HorizontalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
            if (!string.IsNullOrEmpty(s.CommunityScore))
                scoreStack.Children.Add(new Label { Text = s.CommunityScore, FontFamily = "InterBold", FontSize = 8, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
            if (!string.IsNullOrEmpty(s.CommunityScore) && !string.IsNullOrEmpty(s.PersonalScore))
                scoreStack.Children.Add(new BoxView { WidthRequest = 1, HeightRequest = 8, Color = Color.FromArgb("#59FFFFFF"), VerticalOptions = LayoutOptions.Center });
            if (!string.IsNullOrEmpty(s.PersonalScore))
            {
                scoreStack.Children.Add(new Label { Text = "\uf007", FontFamily = "FontAwesome", FontSize = 7, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
                scoreStack.Children.Add(new Label { Text = s.PersonalScore, FontFamily = "InterBold", FontSize = 8, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
            }

            chips.Children.Add(new Border
            {
                Padding = new Thickness(5, 1),
                BackgroundColor = ThemeService.CurrentAccent,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 5 },
                Content = scoreStack
            });
        }
        var airText = !string.IsNullOrEmpty(s.AiredBadge) && !string.IsNullOrEmpty(s.Countdown)
            ? $"{s.AiredBadge} · {s.Countdown}"
            : (s.AiredBadge ?? s.Countdown);
        if (!string.IsNullOrEmpty(airText))
        {
            chips.Children.Add(new Border
            {
                Padding = new Thickness(5, 1),
                BackgroundColor = Color.FromArgb("#E11D48"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 5 },
                Content = new Label { Text = airText, FontFamily = "InterBold", FontSize = 8, TextColor = Colors.White }
            });
        }

        var statusChip = new Border
        {
            Padding = new Thickness(6, 2),
            BackgroundColor = Color.FromArgb("#15293D"),
            Stroke = Color.FromArgb("#33FFFFFF"),
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 5 },
            Content = new HorizontalStackLayout
            {
                Spacing = 3,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new Label { Text = "\uf03a", FontFamily = "FontAwesome", FontSize = 7.5, TextColor = Color.FromArgb("#C0E0FF"), VerticalOptions = LayoutOptions.Center },
                    new Label { Text = s.StatusShort == "C" ? "Completed" : "Watching", FontFamily = "InterSemiBold", FontSize = 8.5, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "▾", FontFamily = "InterBold", FontSize = 8, TextColor = Color.FromArgb("#B3FFFFFF"), VerticalOptions = LayoutOptions.Center }
                }
            }
        };

        var progressChip = new Border
        {
            Padding = new Thickness(6, 2),
            BackgroundColor = Color.FromArgb("#0066FF"),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 5 },
            Content = new Label { Text = s.Progress, FontFamily = "InterBold", FontSize = 8.5, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }
        };

        var bottomRow = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.End,
            Children = { statusChip, progressChip }
        };

        var leftContent = new Grid
        {
            Padding = new Thickness(8, 0, 6, 6),
            RowSpacing = 3,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            }
        };
        leftContent.Add(chips, 0, 0);
        leftContent.Add(bottomRow, 0, 2);

        var stepper = new VerticalStackLayout
        {
            Margin = new Thickness(0),
            Spacing = 0,
            VerticalOptions = LayoutOptions.End,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                new Border
                {
                    WidthRequest = 20,
                    HeightRequest = 20,
                    BackgroundColor = Color.FromArgb("#15293D"),
                    StrokeThickness = 0,
                    HorizontalOptions = LayoutOptions.End,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(6, 0, 0, 0) },
                    Content = new Label { Text = "\uf068", FontFamily = "FontAwesome", FontSize = 8, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
                },
                new Border
                {
                    WidthRequest = 28,
                    HeightRequest = 28,
                    BackgroundColor = ThemeService.CurrentAccent,
                    StrokeThickness = 0,
                    HorizontalOptions = LayoutOptions.End,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(7, 0, 0, 10) },
                    Content = new Label { Text = "\uf067", FontFamily = "FontAwesome", FontSize = 10, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
                }
            }
        };

        var grid = new Grid
        {
            ColumnSpacing = 0,
            RowSpacing = 0,
            ColumnDefinitions =
            {
                new ColumnDefinition(thumbW),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        grid.Add(thumb, 0, 0);
        Grid.SetRowSpan(thumb, 2);
        grid.Add(titleLabel, 1, 0);
        Grid.SetColumnSpan(titleLabel, 2);
        grid.Add(leftContent, 1, 1);
        grid.Add(stepper, 2, 1);

        return new Border
        {
            HeightRequest = rowHeight,
            Padding = new Thickness(0),
            BackgroundColor = Color.FromArgb("#1AFFFFFF"),
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#26FFFFFF"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = grid
        };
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
            var countdownText = showCountdown && !string.IsNullOrEmpty(s.Countdown) ? s.Countdown : null;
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

    private void RefreshAllVisualState()
    {
        try
        {
            UpdateThemeSelectionCards();
            UpdateOptionChips();
            UpdateMiniChrome();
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
        var cards = new[] { ThemeCard0, ThemeCard1, ThemeCard2 };
        var accent = ThemeService.CurrentAccent;
        var normalBorder = ThemeService.CurrentBorder;

        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i] == null) continue;
            bool selected = i == theme;
            cards[i].Stroke = new SolidColorBrush(selected ? accent : normalBorder);
            cards[i].StrokeThickness = selected ? 2.0 : 1.0;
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
        if (ScoreChipRow != null)
            ScoreChipRow.IsVisible = isGrid;
        if (ScoreChipDivider != null)
            ScoreChipDivider.IsVisible = isGrid;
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

        var activeScoreMode = isGrid ? vm.PosterScoreDisplayIndex : 3;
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

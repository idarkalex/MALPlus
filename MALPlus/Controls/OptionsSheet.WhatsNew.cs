using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public enum WhatsNewChoice
{
    Dismiss,
    TryWrapped,
    TryStats,
    Notifications,
    ReportIssue
}

public partial class OptionsSheet
{
    /// <summary>
    ///     Polished release announcement card introducing experimental features for the current version.
    /// </summary>
    public void OpenWhatsNew(
        string version,
        Action<WhatsNewChoice> onChoice)
    {
        try
        {
            ApplyCompactShape();
            Panel.WidthRequest = 348;

            Header.IsVisible = false;
            CloseButton.IsVisible = false;
            BackButton.IsVisible = false;
            SubtitleLabel.IsVisible = false;

            ItemsHost.Clear();

            var accent = ThemeService.CurrentAccent;
            var year = DateTime.Now.Year;

            // 1. Hero section: version pill, title, short intro (clean, no rocket icon)
            var hero = new VerticalStackLayout
            {
                Spacing = 6,
                Padding = new Thickness(4, 8, 4, 10),
                HorizontalOptions = LayoutOptions.Fill
            };

            var versionPill = new Border
            {
                BackgroundColor = accent.WithAlpha(0.14f),
                Stroke = accent.WithAlpha(0.32f),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Padding = new Thickness(10, 3),
                HorizontalOptions = LayoutOptions.Center,
                Content = new Label
                {
                    Text = $"WHAT'S NEW  ·  v{version}",
                    FontFamily = "InterBold",
                    FontSize = 10,
                    CharacterSpacing = 0.7,
                    TextColor = accent,
                    HorizontalTextAlignment = TextAlignment.Center
                }
            };

            var title = new Label
            {
                Text = "Welcome to MAL+",
                FontFamily = "InterBold",
                FontSize = 19,
                Margin = new Thickness(0, 2, 0, 0),
                HorizontalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Center
            };
            title.SetDynamicResource(Label.TextColorProperty, "EmText");

            var subtitle = new Label
            {
                Text = "Three new experimental features are ready to test. Share any bugs or ideas so we can polish them!",
                FontFamily = "Inter",
                FontSize = 12.5,
                HorizontalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.WordWrap
            };
            subtitle.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");

            hero.Add(versionPill);
            hero.Add(title);
            hero.Add(subtitle);
            ItemsHost.Add(hero);

            // 2. Feature highlight cards (directly tappable)
            var cards = new VerticalStackLayout
            {
                Spacing = 6,
                Margin = new Thickness(0, 0, 0, 10)
            };

            cards.Add(BuildWhatsNewFeatureCard(
                iconGlyph: "\uf04b",
                badgeColor: Color.FromArgb("#A78BFA"),
                titleText: $"Wrapped {year}",
                tagText: "BETA",
                tagColor: Color.FromArgb("#A78BFA"),
                descriptionText: "Launch your shareable year-in-review story.",
                onTap: () => SelectChoice(WhatsNewChoice.TryWrapped, onChoice),
                iconOffsetX: 1.5));

            cards.Add(BuildWhatsNewFeatureCard(
                iconGlyph: "\uf201",
                badgeColor: Color.FromArgb("#F59E0B"),
                titleText: "Stats",
                tagText: "BETA",
                tagColor: Color.FromArgb("#F59E0B"),
                descriptionText: "Explore watch time, scores, genres & activity.",
                onTap: () => SelectChoice(WhatsNewChoice.TryStats, onChoice)));

            cards.Add(BuildWhatsNewFeatureCard(
                iconGlyph: "\uf0f3",
                badgeColor: Color.FromArgb("#38BDF8"),
                titleText: "Notifications",
                tagText: "OFF BY DEFAULT",
                tagColor: Color.FromArgb("#38BDF8"),
                descriptionText: "Episode release alerts. Enable or customize in Settings.",
                onTap: () => SelectChoice(WhatsNewChoice.Notifications, onChoice)));

            ItemsHost.Add(cards);

            // 3. Action buttons
            var primaryBtn = CreateActionButton(
                $"Launch Wrapped {year}",
                () => SelectChoice(WhatsNewChoice.TryWrapped, onChoice),
                ActionButtonKind.Primary);
            primaryBtn.Margin = new Thickness(0, 0, 0, 6);
            ItemsHost.Add(primaryBtn);

            var statsBtn = CreateActionButton(
                "Open Stats",
                () => SelectChoice(WhatsNewChoice.TryStats, onChoice),
                ActionButtonKind.Secondary);

            var issueBtn = CreateActionButton(
                "Report issue",
                () => SelectChoice(WhatsNewChoice.ReportIssue, onChoice),
                ActionButtonKind.Ghost);

            ItemsHost.Add(CreateActionPair(statsBtn, issueBtn));

            var gotItLabel = new Label
            {
                Text = "Got it",
                FontFamily = "InterSemiBold",
                FontSize = 13,
                HorizontalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Center,
                Padding = new Thickness(16, 6, 16, 2)
            };
            gotItLabel.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");
            var gotItTap = new TapGestureRecognizer();
            gotItTap.Tapped += (_, _) => SelectChoice(WhatsNewChoice.Dismiss, onChoice);
            gotItLabel.GestureRecognizers.Add(gotItTap);
            ItemsHost.Add(gotItLabel);

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS OpenWhatsNew failed: " + ex.Message);
        }
    }

    private void SelectChoice(WhatsNewChoice choice, Action<WhatsNewChoice> onChoice)
    {
        ClosingByChoice = true;
        Dismiss();
        ClosingByChoice = false;
        onChoice?.Invoke(choice);
    }

    private static Border BuildWhatsNewFeatureCard(
        string iconGlyph,
        Color badgeColor,
        string titleText,
        string tagText,
        Color tagColor,
        string descriptionText,
        Action onTap,
        double iconOffsetX = 0)
    {
        var iconBox = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            BackgroundColor = badgeColor.WithAlpha(0.14f),
            Stroke = badgeColor.WithAlpha(0.28f),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = iconGlyph,
                FontFamily = "FontAwesome",
                FontSize = 15,
                TextColor = badgeColor,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                TranslationX = iconOffsetX
            }
        };

        var titleLabel = new Label
        {
            Text = titleText,
            FontFamily = "InterBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 1
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "EmText");

        var tagPill = new Border
        {
            BackgroundColor = tagColor.WithAlpha(0.15f),
            Stroke = tagColor.WithAlpha(0.28f),
            StrokeThickness = 0.8,
            StrokeShape = new RoundRectangle { CornerRadius = 5 },
            Padding = new Thickness(5, 1),
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = tagText,
                FontFamily = "InterBold",
                FontSize = 8.5,
                CharacterSpacing = 0.4,
                TextColor = tagColor,
                MaxLines = 1
            }
        };

        var titleRow = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center
        };
        titleRow.Add(titleLabel);
        titleRow.Add(tagPill);

        var descLabel = new Label
        {
            Text = descriptionText,
            FontFamily = "Inter",
            FontSize = 11.5,
            LineBreakMode = LineBreakMode.WordWrap
        };
        descLabel.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");

        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center
        };
        textStack.Add(titleRow);
        textStack.Add(descLabel);

        var chevron = new Label
        {
            Text = "\uf054",
            FontFamily = "FontAwesome",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
            Opacity = 0.6
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        row.Add(iconBox, 0, 0);
        row.Add(textStack, 1, 0);
        row.Add(chevron, 2, 0);

        var card = new Border
        {
            BackgroundColor = Color.FromArgb("#14FFFFFF"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(12, 8),
            Content = row
        };
        card.SetDynamicResource(Border.StrokeProperty, "EmBorderBrush");

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap?.Invoke();
        card.GestureRecognizers.Add(tap);

        return card;
    }
}

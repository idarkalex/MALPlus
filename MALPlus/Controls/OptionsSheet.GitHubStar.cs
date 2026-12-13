using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
    /// <summary>
    ///     Non-intrusive GitHub star prompt with a centered hero badge, primary Star CTA,
    ///     and clear Later / No thanks choices.
    /// </summary>
    public void OpenGitHubStar(Action onStar, Action onIssue, Action onFeedback, Action onLater, Action onDismiss)
    {
        try
        {
            ApplyCompactShape();
            Panel.WidthRequest = 340;

            Header.IsVisible = false;
            CloseButton.IsVisible = false;
            BackButton.IsVisible = false;
            SubtitleLabel.IsVisible = false;

            ItemsHost.Clear();

            var hero = new VerticalStackLayout
            {
                Spacing = 10,
                Padding = new Thickness(4, 10, 4, 14),
                HorizontalOptions = LayoutOptions.Fill
            };

            var githubIcon = new Label
            {
                Text = "\uf09b",
                FontFamily = "FontAwesome",
                FontSize = 44,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
            githubIcon.SetDynamicResource(Label.TextColorProperty, "EmText");

            var starPill = new Border
            {
                WidthRequest = 22,
                HeightRequest = 22,
                BackgroundColor = Color.FromArgb("#1F2937"),
                Stroke = Color.FromArgb("#FBBF24"),
                StrokeThickness = 1.2,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 11 },
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.End,
                Content = new Label
                {
                    Text = "\uf005",
                    FontFamily = "FontAwesome",
                    FontSize = 11,
                    TextColor = Color.FromArgb("#FBBF24"),
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center
                }
            };

            var emblem = new Grid
            {
                WidthRequest = 58,
                HeightRequest = 54,
                HorizontalOptions = LayoutOptions.Center
            };
            emblem.Add(githubIcon);
            emblem.Add(starPill);

            var title = new Label
            {
                Text = "Enjoying MAL+?",
                FontFamily = "InterBold",
                FontSize = 18,
                HorizontalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Center
            };
            title.SetDynamicResource(Label.TextColorProperty, "EmText");

            var subtitle = new Label
            {
                Text = "MAL+ is free & open-source. A star on GitHub helps more anime & manga fans discover it — or send us feedback if something feels off.",
                FontFamily = "Inter",
                FontSize = 12.5,
                HorizontalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.WordWrap
            };
            subtitle.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");

            hero.Add(emblem);
            hero.Add(title);
            hero.Add(subtitle);
            ItemsHost.Add(hero);

            var supportRow = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Star)
                },
                ColumnSpacing = 8,
                Margin = new Thickness(0, 0, 0, 10)
            };

            supportRow.Add(BuildSupportCard(
                iconGlyph: "\uf09b",
                iconSize: 15,
                badgeBg: Color.FromArgb("#1AFFFFFF"),
                badgeStroke: Color.FromArgb("#26FFFFFF"),
                iconColor: null,
                titleText: "GitHub Issue",
                subtitleText: "Bug or feature",
                onTap: () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    onIssue?.Invoke();
                }), 0, 0);

            supportRow.Add(BuildSupportCard(
                iconGlyph: "\uf0e0",
                iconSize: 13.5,
                badgeBg: Services.ThemeService.CurrentAccent.WithAlpha(0.10f),
                badgeStroke: Services.ThemeService.CurrentAccent.WithAlpha(0.20f),
                iconColor: Services.ThemeService.CurrentAccent,
                titleText: "Feedback",
                subtitleText: "Send email",
                onTap: () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    onFeedback?.Invoke();
                }), 1, 0);

            ItemsHost.Add(supportRow);

            var starBtn = CreateActionButton("★  Star on GitHub", () =>
            {
                ClosingByChoice = true;
                Dismiss();
                ClosingByChoice = false;
                onStar?.Invoke();
            }, ActionButtonKind.Primary);
            starBtn.Margin = new Thickness(0, 0, 0, 8);
            ItemsHost.Add(starBtn);

            var laterBtn = CreateActionButton("Maybe later", () =>
            {
                ClosingByChoice = true;
                Dismiss();
                ClosingByChoice = false;
                onLater?.Invoke();
            }, ActionButtonKind.Secondary);

            var dismissBtn = CreateActionButton("No thanks", () =>
            {
                ClosingByChoice = true;
                Dismiss();
                ClosingByChoice = false;
                onDismiss?.Invoke();
            }, ActionButtonKind.Ghost);

            ItemsHost.Add(CreateActionPair(laterBtn, dismissBtn));
            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS OpenGitHubStar failed: " + ex.Message);
        }
    }

    private static Border BuildSupportCard(
        string iconGlyph,
        double iconSize,
        Color badgeBg,
        Color badgeStroke,
        Color iconColor,
        string titleText,
        string subtitleText,
        Action onTap)
    {
        var iconLabel = new Label
        {
            Text = iconGlyph,
            FontFamily = "FontAwesome",
            FontSize = iconSize,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        if (iconColor != null)
            iconLabel.TextColor = iconColor;
        else
            iconLabel.SetDynamicResource(Label.TextColorProperty, "EmText");

        var badge = new Border
        {
            WidthRequest = 30,
            HeightRequest = 30,
            BackgroundColor = badgeBg,
            Stroke = badgeStroke,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            VerticalOptions = LayoutOptions.Center,
            Content = iconLabel
        };

        var titleLabel = new Label
        {
            Text = titleText,
            FontFamily = "InterSemiBold",
            FontSize = 12.5,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "EmText");

        var subtitleLabel = new Label
        {
            Text = subtitleText,
            FontFamily = "Inter",
            FontSize = 10,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1
        };
        subtitleLabel.SetDynamicResource(Label.TextColorProperty, "TabChipInactiveText");

        var textStack = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        textStack.Add(titleLabel);
        textStack.Add(subtitleLabel);

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 9,
            InputTransparent = true
        };
        grid.Add(badge, 0, 0);
        grid.Add(textStack, 1, 0);

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(10, 9),
            Content = grid
        };
        card.SetDynamicResource(Border.BackgroundColorProperty, "TabChipInactiveBg");
        card.SetDynamicResource(Border.StrokeProperty, "EmBorderBrush");

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap?.Invoke();
        card.GestureRecognizers.Add(tap);
        return card;
    }
}

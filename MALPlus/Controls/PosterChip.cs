using Microsoft.Maui.Controls.Shapes;

namespace MALPlus.Controls;

/// <summary>
///     Shared blue/white pill chip used on <see cref="AnimePosterCard"/> and the Discover hero.
///     Provides identical shape, padding, font and vertical centering everywhere.
/// </summary>
public sealed class PosterChip : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(PosterChip), string.Empty,
            propertyChanged: (b, _, n) => ((PosterChip)b)._label.Text = n as string ?? string.Empty);

    public static readonly BindableProperty ChipFontSizeProperty =
        BindableProperty.Create(nameof(ChipFontSize), typeof(double), typeof(PosterChip), 9d,
            propertyChanged: (b, _, n) => ((PosterChip)b)._label.FontSize = (double)n);

    private readonly Label _label;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double ChipFontSize
    {
        get => (double)GetValue(ChipFontSizeProperty);
        set => SetValue(ChipFontSizeProperty, value);
    }

    public PosterChip()
    {
        SetDynamicResource(BackgroundColorProperty, "EmAccent");
        Stroke = Colors.Transparent;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 4.5 };
        Padding = new Thickness(6.5, 2.5);
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;

        _label = new Label
        {
            FontFamily = "InterBold",
            FontSize = 9,
            TextColor = Colors.White,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.NoWrap,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };

        Content = _label;
    }
}

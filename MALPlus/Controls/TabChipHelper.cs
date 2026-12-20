using System;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MALPlus.Controls;

/// <summary>
///     Unified Design System helper for MAL+ Option A Tab Chips (Modern Squircle / RoundRectangle 8).
///     Enforces consistent dimensions, corner radius, colors and borders across all tabbed views.
/// </summary>
public static class TabChipHelper
{
    public static Color ActiveBackground => Services.ThemeService.CurrentAccent;
    public static readonly Color ActiveText = Colors.White;
    public static Color InactiveBackground =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveBg", out var val) == true && val is Color c ? c : Color.FromArgb("#141D2B");
    public static Color InactiveText =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveText", out var val) == true && val is Color c ? c : Color.FromArgb("#8FA8C0");
    public static Color InactiveBorder =>
        Application.Current?.Resources.TryGetValue("EmBorder", out var val) == true && val is Color c ? c : Color.FromArgb("#1E3A52");

    public const double ChipHeight = 34;
    public const int ChipCornerRadius = 8;
    public const double ChipFontSize = 13;

    public static Button CreateChip(string text, object commandParameter = null, EventHandler onClicked = null, bool isActive = false)
    {
        var button = new Button
        {
            Text = text,
            CommandParameter = commandParameter
        };
        if (onClicked != null)
        {
            button.Clicked += onClicked;
        }
        ApplyStyle(button, isActive);
        return button;
    }

    public static void ApplyStyle(Button button, bool isActive, double scale = 1)
    {
        if (button == null) return;
        if (scale <= 0 || double.IsNaN(scale))
            scale = 1;
        button.FontFamily = "InterSemiBold";
        button.FontSize = ChipFontSize * scale;
        button.HeightRequest = ChipHeight * scale;
        button.CornerRadius = Math.Max(1, (int)Math.Round(ChipCornerRadius * scale));
        button.Padding = new Thickness(14 * scale, 0);
        // Dynamic resources, not snapshots: ApplyStyle runs on selection
        // change only, so concrete Colors froze the previous palette's
        // accent on the selected chip until the next tap (stuck purple
        // chips after a theme change). The resources update in place.
        if (isActive)
        {
            button.SetDynamicResource(Button.BackgroundColorProperty, "EmAccent");
            button.TextColor = ActiveText;
            button.BorderWidth = 0;
            button.BorderColor = Colors.Transparent;
        }
        else
        {
            button.SetDynamicResource(Button.BackgroundColorProperty, "TabChipInactiveBg");
            button.SetDynamicResource(Button.TextColorProperty, "TabChipInactiveText");
            button.BorderWidth = 1;
            button.SetDynamicResource(Button.BorderColorProperty, "EmBorder");
        }
    }
}

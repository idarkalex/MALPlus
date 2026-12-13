using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.XShared.Utils;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MALPlus.Services;

public sealed record ThemePalette(
    int Id,
    string Name,
    string Description,
    Color Background,
    Color Sheet,
    Color Border,
    Color ChipBg,
    Color ChipText,
    Color SunkenBg,
    Color SunkenBorder,
    Color Accent,
    Color AccentPressed,
    Color AccentSoft,
    bool IsAmoled = false);

public static class ThemeService
{
    public static readonly IReadOnlyList<ThemePalette> Palettes = new List<ThemePalette>
    {
        new(
            Id: 0,
            Name: "Midnight Blue",
            Description: "Deep navy with electric blue",
            Background: Color.FromArgb("#051522"),
            Sheet: Color.FromArgb("#0A1F2E"),
            Border: Color.FromArgb("#1E3A52"),
            ChipBg: Color.FromArgb("#141D2B"),
            ChipText: Color.FromArgb("#8FA8C0"),
            SunkenBg: Color.FromArgb("#061522"),
            SunkenBorder: Color.FromArgb("#162E44"),
            Accent: Color.FromArgb("#0066FF"),
            AccentPressed: Color.FromArgb("#0052CC"),
            AccentSoft: Color.FromArgb("#1F0066FF")),

        new(
            Id: 1,
            Name: "Midnight AMOLED",
            Description: "Pure black with electric blue",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#0A0A0A"),
            Border: Color.FromArgb("#242424"),
            ChipBg: Color.FromArgb("#141414"),
            ChipText: Color.FromArgb("#8FA8C0"),
            SunkenBg: Color.FromArgb("#050505"),
            SunkenBorder: Color.FromArgb("#1C1C1C"),
            Accent: Color.FromArgb("#0066FF"),
            AccentPressed: Color.FromArgb("#0052CC"),
            AccentSoft: Color.FromArgb("#1F0066FF"),
            IsAmoled: true),

        new(
            Id: 2,
            Name: "Crimson Night",
            Description: "Deep burgundy obsidian with vivid crimson",
            Background: Color.FromArgb("#14070B"),
            Sheet: Color.FromArgb("#1E0C12"),
            Border: Color.FromArgb("#3D1A26"),
            ChipBg: Color.FromArgb("#261119"),
            ChipText: Color.FromArgb("#C798A6"),
            SunkenBg: Color.FromArgb("#100509"),
            SunkenBorder: Color.FromArgb("#32151F"),
            Accent: Color.FromArgb("#FF3B5C"),
            AccentPressed: Color.FromArgb("#CC2945"),
            AccentSoft: Color.FromArgb("#24FF3B5C")),

        new(
            Id: 3,
            Name: "Crimson AMOLED",
            Description: "Pure black with vivid crimson",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#0A0608"),
            Border: Color.FromArgb("#2B181F"),
            ChipBg: Color.FromArgb("#160C10"),
            ChipText: Color.FromArgb("#C798A6"),
            SunkenBg: Color.FromArgb("#050304"),
            SunkenBorder: Color.FromArgb("#221218"),
            Accent: Color.FromArgb("#FF3B5C"),
            AccentPressed: Color.FromArgb("#CC2945"),
            AccentSoft: Color.FromArgb("#24FF3B5C"),
            IsAmoled: true),

        new(
            Id: 4,
            Name: "Emerald Forest",
            Description: "Deep pine slate with emerald green",
            Background: Color.FromArgb("#051410"),
            Sheet: Color.FromArgb("#0A1F19"),
            Border: Color.FromArgb("#1B3D32"),
            ChipBg: Color.FromArgb("#122620"),
            ChipText: Color.FromArgb("#8CC2B0"),
            SunkenBg: Color.FromArgb("#04100D"),
            SunkenBorder: Color.FromArgb("#153228"),
            Accent: Color.FromArgb("#10B981"),
            AccentPressed: Color.FromArgb("#059669"),
            AccentSoft: Color.FromArgb("#2410B981")),

        new(
            Id: 5,
            Name: "Emerald AMOLED",
            Description: "Pure black with emerald green",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#060B09"),
            Border: Color.FromArgb("#162E25"),
            ChipBg: Color.FromArgb("#0D1914"),
            ChipText: Color.FromArgb("#8CC2B0"),
            SunkenBg: Color.FromArgb("#030605"),
            SunkenBorder: Color.FromArgb("#12261E"),
            Accent: Color.FromArgb("#10B981"),
            AccentPressed: Color.FromArgb("#059669"),
            AccentSoft: Color.FromArgb("#2410B981"),
            IsAmoled: true),

        new(
            Id: 6,
            Name: "Violet Dusk",
            Description: "Midnight plum with vivid violet",
            Background: Color.FromArgb("#0D081A"),
            Sheet: Color.FromArgb("#160F29"),
            Border: Color.FromArgb("#2E2052"),
            ChipBg: Color.FromArgb("#1E1536"),
            ChipText: Color.FromArgb("#AC9BD1"),
            SunkenBg: Color.FromArgb("#0A0614"),
            SunkenBorder: Color.FromArgb("#251A42"),
            Accent: Color.FromArgb("#8B5CF6"),
            AccentPressed: Color.FromArgb("#7C3AED"),
            AccentSoft: Color.FromArgb("#248B5CF6")),

        new(
            Id: 7,
            Name: "Violet AMOLED",
            Description: "Pure black with vivid violet",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#08060E"),
            Border: Color.FromArgb("#23193D"),
            ChipBg: Color.FromArgb("#110C1F"),
            ChipText: Color.FromArgb("#AC9BD1"),
            SunkenBg: Color.FromArgb("#040307"),
            SunkenBorder: Color.FromArgb("#1C1430"),
            Accent: Color.FromArgb("#8B5CF6"),
            AccentPressed: Color.FromArgb("#7C3AED"),
            AccentSoft: Color.FromArgb("#248B5CF6"),
            IsAmoled: true),

        new(
            Id: 8,
            Name: "Sakura Night",
            Description: "Dark plum charcoal with sakura rose",
            Background: Color.FromArgb("#130912"),
            Sheet: Color.FromArgb("#1D0F1C"),
            Border: Color.FromArgb("#3B2038"),
            ChipBg: Color.FromArgb("#261425"),
            ChipText: Color.FromArgb("#CCA0C7"),
            SunkenBg: Color.FromArgb("#0E060D"),
            SunkenBorder: Color.FromArgb("#2F192D"),
            Accent: Color.FromArgb("#EC4899"),
            AccentPressed: Color.FromArgb("#DB2777"),
            AccentSoft: Color.FromArgb("#24EC4899")),

        new(
            Id: 9,
            Name: "Sakura AMOLED",
            Description: "Pure black with sakura rose",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#0B060B"),
            Border: Color.FromArgb("#2E182B"),
            ChipBg: Color.FromArgb("#170C16"),
            ChipText: Color.FromArgb("#CCA0C7"),
            SunkenBg: Color.FromArgb("#050305"),
            SunkenBorder: Color.FromArgb("#241322"),
            Accent: Color.FromArgb("#EC4899"),
            AccentPressed: Color.FromArgb("#DB2777"),
            AccentSoft: Color.FromArgb("#24EC4899"),
            IsAmoled: true),

        new(
            Id: 10,
            Name: "Amber Obsidian",
            Description: "Warm obsidian with golden amber",
            Background: Color.FromArgb("#100D08"),
            Sheet: Color.FromArgb("#1A150E"),
            Border: Color.FromArgb("#362B1C"),
            ChipBg: Color.FromArgb("#241D13"),
            ChipText: Color.FromArgb("#C7B697"),
            SunkenBg: Color.FromArgb("#0B0905"),
            SunkenBorder: Color.FromArgb("#2B2216"),
            Accent: Color.FromArgb("#F59E0B"),
            AccentPressed: Color.FromArgb("#D97706"),
            AccentSoft: Color.FromArgb("#24F59E0B")),

        new(
            Id: 11,
            Name: "Amber AMOLED",
            Description: "Pure black with golden amber",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#0A0805"),
            Border: Color.FromArgb("#2B2216"),
            ChipBg: Color.FromArgb("#16110A"),
            ChipText: Color.FromArgb("#C7B697"),
            SunkenBg: Color.FromArgb("#050402"),
            SunkenBorder: Color.FromArgb("#221B11"),
            Accent: Color.FromArgb("#F59E0B"),
            AccentPressed: Color.FromArgb("#D97706"),
            AccentSoft: Color.FromArgb("#24F59E0B"),
            IsAmoled: true),

        new(
            Id: 12,
            Name: "Cyber Cyan",
            Description: "Deep abyssal teal with neon cyan",
            Background: Color.FromArgb("#041218"),
            Sheet: Color.FromArgb("#081C24"),
            Border: Color.FromArgb("#163845"),
            ChipBg: Color.FromArgb("#0F242E"),
            ChipText: Color.FromArgb("#87BAC9"),
            SunkenBg: Color.FromArgb("#030E13"),
            SunkenBorder: Color.FromArgb("#112D38"),
            Accent: Color.FromArgb("#06B6D4"),
            AccentPressed: Color.FromArgb("#0891B2"),
            AccentSoft: Color.FromArgb("#2406B6D4")),

        new(
            Id: 13,
            Name: "Cyan AMOLED",
            Description: "Pure black with neon cyan",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#050A0C"),
            Border: Color.FromArgb("#142D38"),
            ChipBg: Color.FromArgb("#0A171C"),
            ChipText: Color.FromArgb("#87BAC9"),
            SunkenBg: Color.FromArgb("#020506"),
            SunkenBorder: Color.FromArgb("#10242D"),
            Accent: Color.FromArgb("#06B6D4"),
            AccentPressed: Color.FromArgb("#0891B2"),
            AccentSoft: Color.FromArgb("#2406B6D4"),
            IsAmoled: true),

        new(
            Id: 14,
            Name: "Nordic Slate",
            Description: "Cool slate gray with ice blue",
            Background: Color.FromArgb("#0E1117"),
            Sheet: Color.FromArgb("#161B22"),
            Border: Color.FromArgb("#2B333F"),
            ChipBg: Color.FromArgb("#1D242E"),
            ChipText: Color.FromArgb("#98A6B8"),
            SunkenBg: Color.FromArgb("#0A0D12"),
            SunkenBorder: Color.FromArgb("#232A34"),
            Accent: Color.FromArgb("#3B82F6"),
            AccentPressed: Color.FromArgb("#2563EB"),
            AccentSoft: Color.FromArgb("#243B82F6")),

        new(
            Id: 15,
            Name: "Slate AMOLED",
            Description: "Pure black with ice blue",
            Background: Color.FromArgb("#000000"),
            Sheet: Color.FromArgb("#080A0D"),
            Border: Color.FromArgb("#212730"),
            ChipBg: Color.FromArgb("#11151B"),
            ChipText: Color.FromArgb("#98A6B8"),
            SunkenBg: Color.FromArgb("#040507"),
            SunkenBorder: Color.FromArgb("#1A1F26"),
            Accent: Color.FromArgb("#3B82F6"),
            AccentPressed: Color.FromArgb("#2563EB"),
            AccentSoft: Color.FromArgb("#243B82F6"),
            IsAmoled: true)
    };

    // Legacy static color fields kept for backwards compatibility
    public static readonly Color DarkBackground = Palettes[0].Background;
    public static readonly Color DarkSheet = Palettes[0].Sheet;
    public static readonly Color DarkBorder = Palettes[0].Border;
    public static readonly Color DarkChipBg = Palettes[0].ChipBg;
    public static readonly Color DarkChipText = Palettes[0].ChipText;
    public static readonly Color DarkSunkenBg = Palettes[0].SunkenBg;
    public static readonly Color DarkSunkenBorder = Palettes[0].SunkenBorder;

    public static readonly Color CharcoalBackground = Palettes[1].Background;
    public static readonly Color CharcoalSheet = Palettes[1].Sheet;
    public static readonly Color CharcoalBorder = Palettes[1].Border;
    public static readonly Color CharcoalChipBg = Palettes[1].ChipBg;
    public static readonly Color CharcoalChipText = Palettes[1].ChipText;
    public static readonly Color CharcoalSunkenBg = Palettes[1].SunkenBg;
    public static readonly Color CharcoalSunkenBorder = Palettes[1].SunkenBorder;

    public static readonly Color RealDarkBackground = Color.FromArgb("#000000");
    public static readonly Color RealDarkSheet = Color.FromArgb("#000000");
    public static readonly Color RealDarkBorder = Color.FromArgb("#282828");
    public static readonly Color RealDarkChipBg = Color.FromArgb("#121212");
    public static readonly Color RealDarkChipText = Palettes[1].ChipText;
    public static readonly Color RealDarkSunkenBg = Color.FromArgb("#050505");
    public static readonly Color RealDarkSunkenBorder = Color.FromArgb("#222222");

    public static Color AmoledBackground => RealDarkBackground;
    public static Color AmoledSheet => IsRealDark ? RealDarkSheet : CharcoalSheet;
    public static Color AmoledBorder => IsRealDark ? RealDarkBorder : CharcoalBorder;
    public static Color AmoledChipBg => IsRealDark ? RealDarkChipBg : CharcoalChipBg;
    public static Color AmoledChipText => RealDarkChipText;

    public static bool IsAmoled => CurrentPalette.IsAmoled;
    public static bool IsRealDark => CurrentPalette.IsAmoled;

    public static ThemePalette GetPalette(int themeId) =>
        themeId >= 0 && themeId < Palettes.Count ? Palettes[themeId] : Palettes[0];

    public static ThemePalette CurrentPalette => GetPalette(Settings.AppTheme);

    public static Color CurrentBackground => CurrentPalette.Background;
    public static Color CurrentSheet => CurrentPalette.Sheet;
    public static Color CurrentBorder => CurrentPalette.Border;
    public static Color CurrentChipBg => CurrentPalette.ChipBg;
    public static Color CurrentChipText => CurrentPalette.ChipText;
    public static Color CurrentSunkenBg => CurrentPalette.SunkenBg;
    public static Color CurrentSunkenBorder => CurrentPalette.SunkenBorder;
    public static Color CurrentAccent => CurrentPalette.Accent;
    public static Color CurrentAccentPressed => CurrentPalette.AccentPressed;
    public static Color CurrentAccentSoft => CurrentPalette.AccentSoft;
    public static Color CurrentAccentBorder => CurrentPalette.Accent.WithAlpha(0.32f);
    public static Color CurrentAccentLight => Lighten(CurrentPalette.Accent, 0.38f);

    private static Color Lighten(Color c, float amount) =>
        Color.FromRgba(
            c.Red + (1f - c.Red) * amount,
            c.Green + (1f - c.Green) * amount,
            c.Blue + (1f - c.Blue) * amount,
            1f);

    public static event Action ThemeChanged;

    public static void ApplyTheme()
    {
        var palette = CurrentPalette;
        var bg = palette.Background;
        var sheet = palette.Sheet;
        var border = palette.Border;
        var chipBg = palette.ChipBg;
        var chipText = palette.ChipText;
        var sunkenBg = palette.SunkenBg;
        var sunkenBorder = palette.SunkenBorder;
        var accent = palette.Accent;
        var accentPressed = palette.AccentPressed;
        var accentSoft = palette.AccentSoft;

        if (Application.Current?.Resources != null)
        {
            var res = Application.Current.Resources;
            res["EmBackground"] = bg;
            res["EmSheet"] = sheet;
            res["EmBorder"] = border;
            res["EmBorderBrush"] = new SolidColorBrush(border);
            res["EmBackgroundBrush"] = new SolidColorBrush(bg);
            res["EmSheetBrush"] = new SolidColorBrush(sheet);
            res["TabChipInactiveBg"] = chipBg;
            res["TabChipInactiveText"] = chipText;
            res["EmSunkenBg"] = sunkenBg;
            res["EmSunkenBgBrush"] = new SolidColorBrush(sunkenBg);
            res["EmSunkenBorder"] = sunkenBorder;
            res["EmSunkenBorderBrush"] = new SolidColorBrush(sunkenBorder);
            res["EmAccent"] = accent;
            res["EmAccentBrush"] = new SolidColorBrush(accent);
            res["EmAccentPressed"] = accentPressed;
            res["EmAccentSoft"] = accentSoft;
            res["EmAccentSoftBrush"] = new SolidColorBrush(accentSoft);
            var accentBorder = CurrentAccentBorder;
            var accentLight = CurrentAccentLight;
            res["EmAccentBorder"] = accentBorder;
            res["EmAccentBorderBrush"] = new SolidColorBrush(accentBorder);
            res["EmAccentLight"] = accentLight;
            res["EmAccentLightBrush"] = new SolidColorBrush(accentLight);
            res["EmBgGradTop"] = bg.WithAlpha(0.70f);
            res["EmBgGradMid"] = bg.WithAlpha(0.80f);
            res["EmBgGradBot"] = bg;
        }

        // Keep Core CSS / HTML helpers in sync with the active palette
        CssManagerBase.ThemeBackgroundHex = bg.ToArgbHex();
        CssManagerBase.ThemeSheetHex = sheet.ToArgbHex();
        CssManagerBase.ThemeBorderHex = border.ToArgbHex();
        CssManagerBase.ThemeAccentHex = accent.ToArgbHex();
        CssManagerBase.ThemeTextHex = "#FFFFFF";
        CssManagerBase.ThemeBodyTextHex = Lighten(chipText, 0.55f).ToArgbHex();
        CssManagerBase.ThemeSecondaryHex = chipText.ToArgbHex();

        // Notify Shell pager / host bar
        if (Shell.Current is AppShell shell)
        {
            shell.RefreshTheme();
        }

        // Update BottomNavBar instances
        BottomNavBar.ApplyThemeToAll();

        // Update Android window bars
#if ANDROID
        MainActivity.SetWindowThemeColors(IsAmoled);
#endif

        ThemeChanged?.Invoke();
    }

    public static void ApplyTheme(bool isAmoled)
    {
        Settings.DarkThemeAmoled = isAmoled;
        ApplyTheme();
    }

    public static async Task<int?> PickThemeAsync(int currentThemeId)
    {
        var rows = Palettes.Select((p, idx) =>
        {
            var darkSwatch = p.IsAmoled
                ? Colors.Black
                : Color.FromRgba(
                    p.Border.Red + (p.Accent.Red - p.Border.Red) * 0.18f,
                    p.Border.Green + (p.Accent.Green - p.Border.Green) * 0.18f,
                    p.Border.Blue + (p.Accent.Blue - p.Border.Blue) * 0.18f,
                    1f);
            return new OptionsSheetItem(
                p.Name,
                icon: null,
                value: idx == currentThemeId ? "✓" : null,
                swatchPrimary: p.Accent,
                swatchSecondary: darkSwatch);
        }).ToList();

        var picked = await OptionsSheetHost.PickAsync("Theme", "Colorful & AMOLED palettes", rows, columns: 2);
        if (string.IsNullOrEmpty(picked))
            return null;

        for (int i = 0; i < Palettes.Count; i++)
        {
            if (Palettes[i].Name == picked)
                return i;
        }
        return null;
    }
}

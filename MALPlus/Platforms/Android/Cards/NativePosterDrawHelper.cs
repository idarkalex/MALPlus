#if ANDROID
using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Paint = global::Android.Graphics.Paint;
using MALPlus.Services;
using MALPlus.XShared.ViewModels;
using MauiColor = Microsoft.Maui.Graphics.Color;

namespace MALPlus.Platforms.Android.Cards;

internal struct PosterCardData
{
    public string PosterUrl;
    public string Title;
    public string TypeTag;
    public string ScoreTag;
    public string PersonalScoreTag;
    public string SeasonTag;
    public string BottomAirTag;
    public string BadgeAccent;
    public string BadgeMain;
    public string BadgeExtra;
    public string RankTag;
    public bool IndicatorsVisible;
    public bool TagsPresent;
    public bool NotePresent;
    public bool QuickStepEnabled;
    public bool CenterTitle;
    public bool ShowProgress;
    public double ProgressFraction;
    public bool IsOnMyList;
    public bool CanPlus;
    public bool CanMinus;
    public bool TitleOverlay;
    public float ExplicitCornerRadiusDp; // < 0 means follow Settings.RoundedPosters
    public object Tag;
    public AnimeItemViewModel Vm;

    public static PosterCardData FromViewModel(
        AnimeItemViewModel vm,
        bool showEntryIndicators,
        bool quickStepEnabled,
        bool centerTitle)
    {
        if (vm == null)
            return default;

        double fraction = 0;
        if (MALPlus.XShared.Utils.Settings.ShowPosterProgressBar)
        {
            int total = vm.AllEpisodesFocused;
            int watched = vm.MyEpisodesFocused;
            bool inProgress = total > 0 && watched > 0 && watched < total &&
                              (vm.MyStatus == MALPlus.Models.Enums.AnimeStatus.Watching ||
                               vm.MyStatus == MALPlus.Models.Enums.AnimeStatus.OnHold ||
                               vm.MyStatus == MALPlus.Models.Enums.AnimeStatus.Dropped);
            if (inProgress)
                fraction = Math.Min(1.0, (double)watched / total);
        }

        bool canPlus = vm.IncrementEpsVisibility &&
                       (vm.AllEpisodesFocused == 0 || vm.MyEpisodesFocused < vm.AllEpisodesFocused);
        bool canMinus = vm.MyEpisodesFocused > 0;

        return new PosterCardData
        {
            PosterUrl = vm.ImgUrl,
            Title = vm.Title ?? string.Empty,
            TypeTag = vm.TypeTag,
            ScoreTag = vm.CardScore,
            PersonalScoreTag = vm.CardPersonalScore,
            SeasonTag = vm.SeasonTag,
            BottomAirTag = vm.BottomAirTag,
            BadgeAccent = vm.LibraryBadgeAccent,
            BadgeMain = vm.LibraryBadgeMain,
            BadgeExtra = null,
            RankTag = vm.RankBind,
            IndicatorsVisible = showEntryIndicators,
            TagsPresent = vm.HasTags,
            NotePresent = vm.HasNote,
            QuickStepEnabled = quickStepEnabled,
            CenterTitle = centerTitle,
            ShowProgress = fraction > 0,
            ProgressFraction = fraction,
            IsOnMyList = vm.IsOnMyList,
            CanPlus = canPlus,
            CanMinus = canMinus,
            TitleOverlay = true,
            ExplicitCornerRadiusDp = -1f,
            Tag = vm,
            Vm = vm
        };
    }
}

/// <summary>
///     Shared static typefaces, paints, shaders and theme color ints for native Canvas cards.
///     Zero per-frame allocations on the Android UI thread.
/// </summary>
internal static class NativePosterDrawHelper
{
    public const int WhiteArgb = unchecked((int)0xFFFFFFFF);
    public const int SeparatorArgb = unchecked((int)0x59FFFFFF); // #59FFFFFF
    public const int MutedTextArgb = unchecked((int)0xCCFFFFFF);

    public static int AccentArgb { get; private set; } = unchecked((int)0xFF0066FF);
    public static int SheetArgb { get; private set; } = unchecked((int)0xFF0A1F2E);
    public static int BackgroundArgb { get; private set; } = unchecked((int)0xFF051522);
    public static int BorderArgb { get; private set; } = unchecked((int)0xFF1E3A52);
    public static int ChipBgArgb { get; private set; } = unchecked((int)0xFF141D2B);
    public static int ChipTextArgb { get; private set; } = unchecked((int)0xFF8FA8C0);

    public static Typeface InterRegular { get; private set; }
    public static Typeface InterBold { get; private set; }
    public static Typeface FontAwesome { get; private set; }

    public static readonly Paint FillPaint = new(PaintFlags.AntiAlias);
    public static readonly Paint StrokePaint = new(PaintFlags.AntiAlias);
    public static readonly Paint TextPaint = new(PaintFlags.AntiAlias | PaintFlags.SubpixelText);
    public static readonly Paint ScrimPaint = new(PaintFlags.AntiAlias | PaintFlags.Dither);

    private static readonly Dictionary<int, LinearGradient> ScrimCache = new();
    private static bool _initialized;

    static NativePosterDrawHelper()
    {
        StrokePaint.SetStyle(Paint.Style.Stroke);
        FillPaint.SetStyle(Paint.Style.Fill);
    }

    public static void EnsureInitialized(Context context)
    {
        if (_initialized)
            return;
        _initialized = true;

        try
        {
            var assets = context?.Assets ?? global::Android.App.Application.Context.Assets;
            InterRegular = Typeface.CreateFromAsset(assets, "inter_regular.ttf") ?? Typeface.Default;
            InterBold = Typeface.CreateFromAsset(assets, "inter_bold.ttf") ?? Typeface.DefaultBold;
            FontAwesome = Typeface.CreateFromAsset(assets, "fontawesomewebfont.ttf") ?? Typeface.Default;
        }
        catch
        {
            InterRegular = Typeface.Default;
            InterBold = Typeface.DefaultBold;
            FontAwesome = Typeface.Default;
        }

        RefreshThemeColors();
        ThemeService.ThemeChanged -= RefreshThemeColors;
        ThemeService.ThemeChanged += RefreshThemeColors;
    }

    public static void RefreshThemeColors()
    {
        AccentArgb = ToArgb(ThemeService.CurrentAccent);
        SheetArgb = ToArgb(ThemeService.CurrentSheet);
        BackgroundArgb = ToArgb(ThemeService.CurrentBackground);
        BorderArgb = ToArgb(ThemeService.CurrentBorder);
        ChipBgArgb = ToArgb(ThemeService.CurrentChipBg);
        ChipTextArgb = ToArgb(ThemeService.CurrentChipText);
    }

    public static int ToArgb(MauiColor c)
    {
        if (c == null)
            return WhiteArgb;
        int a = Math.Clamp((int)Math.Round(c.Alpha * 255f), 0, 255);
        int r = Math.Clamp((int)Math.Round(c.Red * 255f), 0, 255);
        int g = Math.Clamp((int)Math.Round(c.Green * 255f), 0, 255);
        int b = Math.Clamp((int)Math.Round(c.Blue * 255f), 0, 255);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    public static LinearGradient GetScrimShader(int heightPx)
    {
        int key = Math.Max(1, heightPx);
        if (ScrimCache.TryGetValue(key, out var existing))
            return existing;

        if (ScrimCache.Count > 16)
            ScrimCache.Clear();

        var shader = new LinearGradient(
            0f,
            0f,
            0f,
            key,
            new[] { 0x00000000, unchecked((int)0xB3000000), unchecked((int)0xE6000000) },
            new[] { 0.45f, 0.75f, 1.0f },
            Shader.TileMode.Clamp);
        ScrimCache[key] = shader;
        return shader;
    }

    public static void WrapTwoLines(string text, Paint paint, float maxWidthPx, out string line1, out string line2)
    {
        line1 = null;
        line2 = null;
        if (string.IsNullOrWhiteSpace(text) || maxWidthPx <= 4f)
            return;

        string clean = text.Trim();
        int len = clean.Length;
        int count1 = paint.BreakText(clean, true, maxWidthPx, null);
        if (count1 >= len)
        {
            line1 = clean;
            return;
        }

        if (count1 <= 0)
            return;

        // Prefer breaking at the last whitespace within the second half of line 1
        int breakIdx = count1;
        int lastSpace = clean.LastIndexOf(' ', Math.Min(count1, len - 1));
        if (lastSpace > count1 / 3)
            breakIdx = lastSpace;

        line1 = clean.Substring(0, breakIdx).TrimEnd();
        int start2 = breakIdx;
        while (start2 < len && clean[start2] == ' ')
            start2++;

        if (start2 >= len)
            return;

        string rest = clean.Substring(start2);
        int count2 = paint.BreakText(rest, true, maxWidthPx, null);
        if (count2 >= rest.Length)
        {
            line2 = rest;
            return;
        }

        float ellipsisW = paint.MeasureText("…");
        int fit2 = paint.BreakText(rest, true, Math.Max(0f, maxWidthPx - ellipsisW), null);
        line2 = (fit2 > 0 ? rest.Substring(0, fit2).TrimEnd() : string.Empty) + "…";
    }

    public static string EllipsizeSingleLine(string text, Paint paint, float maxWidthPx)
    {
        if (string.IsNullOrEmpty(text) || maxWidthPx <= 4f)
            return string.Empty;
        int count = paint.BreakText(text, true, maxWidthPx, null);
        if (count >= text.Length)
            return text;
        float ellipsisW = paint.MeasureText("…");
        int fit = paint.BreakText(text, true, Math.Max(0f, maxWidthPx - ellipsisW), null);
        return (fit > 0 ? text.Substring(0, fit).TrimEnd() : string.Empty) + "…";
    }

    public static void UpdateAspectFillMatrix(Matrix matrix, int bmpW, int bmpH, float dstW, float dstH)
    {
        matrix.Reset();
        if (bmpW <= 0 || bmpH <= 0 || dstW <= 0f || dstH <= 0f)
            return;
        float scale = Math.Max(dstW / bmpW, dstH / bmpH);
        float dx = (dstW - bmpW * scale) * 0.5f;
        float dy = (dstH - bmpH * scale) * 0.5f;
        matrix.SetScale(scale, scale);
        matrix.PostTranslate(dx, dy);
    }
}
#endif

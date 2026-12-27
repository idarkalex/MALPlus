#if ANDROID
using System;
using System.ComponentModel;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Color = global::Android.Graphics.Color;
using Path = global::Android.Graphics.Path;
using Paint = global::Android.Graphics.Paint;
using RectF = global::Android.Graphics.RectF;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Platforms.Android.Cards;

/// <summary>
///     Single-view hardware-accelerated Canvas poster card for Android RecyclerViews.
///     Replaces the ~45-View / ~53-binding MAUI AnimePosterCard tree while preserving
///     visual parity across grid lists, Discover rails, themes, quick-step and gestures.
/// </summary>
internal sealed class NativePosterCardView : global::Android.Views.View, GestureDetector.IOnGestureListener
{
    private readonly float _density;
    private readonly GestureDetector _gestureDetector;
    private readonly Action<object> _onTap;
    private readonly Action<object> _onLongPress;

    private PosterCardData _data;
    private AnimeItemViewModel _subscribedVm;
    private string _appliedPosterUrl;
    private int _posterSeq;
    private Bitmap _bitmap;
    private BitmapShader _bitmapShader;
    private Bitmap _shaderBitmap;
    private readonly Matrix _shaderMatrix = new();
    private readonly Paint _bitmapPaint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Path _quickPath = new();
    private readonly float[] _quickRadii = new float[8];

    private readonly RectF _posterRect = new();
    private readonly RectF _tempRect = new();
    private readonly RectF _plusRect = new();
    private readonly RectF _minusRect = new();
    private bool _hasPlusHit;
    private bool _hasMinusHit;

    // Cached wrapped title lines invalidated only when text/width/mode/scale change.
    private string _cachedTitleText;
    private int _cachedTitleWidthPx = -1;
    private bool _cachedTitleBelow;
    private float _cachedTitleScale = -1f;
    private string _titleLine1;
    private string _titleLine2;

    // Reusable static-ish per-card width/height cache
    private float _lastPosterW;
    private float _lastPosterH;

    private bool _showIndicators;
    private bool _quickStepEnabled;
    private bool _centerTitle;
    private bool _isDiscoveryMode;
    private Func<object, PosterCardData> _customBinder;

    public NativePosterCardView(
        Context context,
        Action<object> onTap,
        Action<object> onLongPress) : base(context)
    {
        NativePosterDrawHelper.EnsureInitialized(context);
        _density = context?.Resources?.DisplayMetrics?.Density ?? 1f;
        _onTap = onTap;
        _onLongPress = onLongPress;
        _gestureDetector = new GestureDetector(context, this);
        Clickable = true;
        Focusable = false;
        SetWillNotDraw(false);
    }

    public void Bind(
        AnimeItemViewModel vm,
        bool showEntryIndicators,
        bool quickStepEnabled,
        bool centerTitle)
    {
        _isDiscoveryMode = false;
        _customBinder = null;
        _showIndicators = showEntryIndicators;
        _quickStepEnabled = quickStepEnabled;
        _centerTitle = centerTitle;

        if (!ReferenceEquals(_subscribedVm, vm))
        {
            UnsubscribeVm();
            _subscribedVm = vm;
            if (_subscribedVm != null)
                _subscribedVm.PropertyChanged += OnVmPropertyChanged;
        }

        ApplyData(PosterCardData.FromViewModel(vm, showEntryIndicators, quickStepEnabled, centerTitle), forceImage: false);
    }

    public void BindCustom(PosterCardData data, AnimeItemViewModel liveVm, Func<object, PosterCardData> rebinder)
    {
        _isDiscoveryMode = true;
        _customBinder = rebinder;

        if (!ReferenceEquals(_subscribedVm, liveVm))
        {
            UnsubscribeVm();
            _subscribedVm = liveVm;
            if (_subscribedVm != null)
                _subscribedVm.PropertyChanged += OnVmPropertyChanged;
        }

        ApplyData(data, forceImage: false);
    }

    public void Unbind()
    {
        UnsubscribeVm();
        _posterSeq++;
        _appliedPosterUrl = null;
        _bitmap = null;
        _bitmapShader = null;
        _shaderBitmap = null;
        _bitmapPaint.SetShader(null);
        _data = default;
        _cachedTitleText = null;
        _hasPlusHit = false;
        _hasMinusHit = false;
    }

    private void DetachVmSubscription()
    {
        if (_subscribedVm != null)
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
    }

    private void UnsubscribeVm()
    {
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        var name = e.PropertyName;
        if (name != nameof(AnimeItemViewModel.MyEpisodes) &&
            name != nameof(AnimeItemViewModel.IncrementEpsVisibility) &&
            name != nameof(AnimeItemViewModel.DecrementEpsVisibility) &&
            name != nameof(AnimeItemViewModel.MyStatus) &&
            name != nameof(AnimeItemViewModel.IsOnMyList) &&
            name != nameof(AnimeItemViewModel.LibraryBadgeMain) &&
            name != nameof(AnimeItemViewModel.LibraryBadgeAccent) &&
            name != nameof(AnimeItemViewModel.BottomAirTag) &&
            name != nameof(AnimeItemViewModel.TimeTillNextAirCache) &&
            name != nameof(AnimeItemViewModel.HasTags) &&
            name != nameof(AnimeItemViewModel.HasNote) &&
            name != nameof(AnimeItemViewModel.Title) &&
            name != nameof(AnimeItemViewModel.ImgUrl) &&
            name != nameof(AnimeItemViewModel.CardPersonalScore) &&
            name != nameof(AnimeItemViewModel.CardScore))
        {
            return;
        }

        void Refresh()
        {
            if (_subscribedVm == null)
                return;
            if (_isDiscoveryMode && _customBinder != null)
                ApplyData(_customBinder(_data.Tag), forceImage: false);
            else if (!_isDiscoveryMode)
                ApplyData(PosterCardData.FromViewModel(_subscribedVm, _showIndicators, _quickStepEnabled, _centerTitle), forceImage: false);
        }

        if (Microsoft.Maui.ApplicationModel.MainThread.IsMainThread)
            Refresh();
        else
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(Refresh);
    }

    private void ApplyData(PosterCardData data, bool forceImage)
    {
        _data = data;
        var url = data.PosterUrl;
        if (forceImage || !string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal))
        {
            _appliedPosterUrl = url;
            var seq = ++_posterSeq;
            _bitmap = null;
            _shaderBitmap = null;
            _bitmapShader = null;
            _bitmapPaint.SetShader(null);

            if (!string.IsNullOrWhiteSpace(url))
            {
                AndroidPosterThumbnailCache.ApplyToCallback(
                    url,
                    () => _posterSeq == seq && string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal),
                    bmp =>
                    {
                        if (_posterSeq != seq || bmp == null || bmp.IsRecycled)
                            return;
                        _bitmap = bmp;
                        Invalidate();
                    });
            }
        }

        Invalidate();
    }

    public void RefreshStyle()
    {
        _cachedTitleText = null;
        if (!_isDiscoveryMode && _subscribedVm != null)
            _data = PosterCardData.FromViewModel(_subscribedVm, _showIndicators, _quickStepEnabled, _centerTitle);
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        DetachVmSubscription();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
            if (_isDiscoveryMode && _customBinder != null)
                ApplyData(_customBinder(_data.Tag), forceImage: false);
            else if (!_isDiscoveryMode)
                ApplyData(PosterCardData.FromViewModel(_subscribedVm, _showIndicators, _quickStepEnabled, _centerTitle), forceImage: false);
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        int w = Width;
        int h = Height;
        if (w <= 0 || h <= 0)
            return;

        float d = _density;
        float widthDp = w / d;
        float s = Math.Clamp(widthDp / 135f, 0.7f, 2.4f);

        bool titleBelow = _data.TitleOverlay && Settings.PosterTitleBelow;
        bool titleOverlay = _data.TitleOverlay && !Settings.PosterTitleBelow;

        float footerPx = titleBelow ? (float)(MALPlus.Controls.AnimePosterCard.GetTitleFooterHeight(widthDp) * d) : 0f;
        float posterH = Math.Max(1f, h - footerPx);
        _posterRect.Set(0f, 0f, w, posterH);

        float cornerDp = _data.ExplicitCornerRadiusDp >= 0f
            ? _data.ExplicitCornerRadiusDp
            : (Settings.RoundedPosters ? 10f : 0f);
        float cornerPx = cornerDp * d;

        var fill = NativePosterDrawHelper.FillPaint;
        var text = NativePosterDrawHelper.TextPaint;

        // 1. Poster placeholder background
        fill.Color = new Color(NativePosterDrawHelper.SheetArgb);
        if (cornerPx > 0.5f)
            canvas.DrawRoundRect(_posterRect, cornerPx, cornerPx, fill);
        else
            canvas.DrawRect(_posterRect, fill);

        // 2. Poster bitmap (rounded AspectFill via cached BitmapShader)
        var bmp = _bitmap;
        if (bmp != null && !bmp.IsRecycled)
        {
            if (!ReferenceEquals(_shaderBitmap, bmp) || _bitmapShader == null)
            {
                _shaderBitmap = bmp;
                _bitmapShader = new BitmapShader(bmp, Shader.TileMode.Clamp, Shader.TileMode.Clamp);
                _bitmapPaint.SetShader(_bitmapShader);
                _lastPosterW = -1f;
            }
            if (Math.Abs(_lastPosterW - w) > 0.5f || Math.Abs(_lastPosterH - posterH) > 0.5f)
            {
                _lastPosterW = w;
                _lastPosterH = posterH;
                NativePosterDrawHelper.UpdateAspectFillMatrix(_shaderMatrix, bmp.Width, bmp.Height, w, posterH);
                _bitmapShader.SetLocalMatrix(_shaderMatrix);
            }
            if (cornerPx > 0.5f)
                canvas.DrawRoundRect(_posterRect, cornerPx, cornerPx, _bitmapPaint);
            else
                canvas.DrawRect(_posterRect, _bitmapPaint);
        }

        // 3. Bottom scrim when title is overlaid
        if (titleOverlay)
        {
            var scrim = NativePosterDrawHelper.ScrimPaint;
            scrim.SetShader(NativePosterDrawHelper.GetScrimShader((int)Math.Round(posterH)));
            if (cornerPx > 0.5f)
                canvas.DrawRoundRect(_posterRect, cornerPx, cornerPx, scrim);
            else
                canvas.DrawRect(_posterRect, scrim);
        }

        float chipPadX = 6.5f * s * d;
        float chipPadY = 2.5f * s * d;
        float chipFontPx = 10f * s * d;
        float chipSpacing = 4f * d;
        float sideMargin = 6f * s * d;
        int accentArgb = NativePosterDrawHelper.AccentArgb;

        text.SetTypeface(NativePosterDrawHelper.InterBold);
        text.TextSize = chipFontPx;
        var chipFm = text.GetFontMetrics();
        // Match the fuller rounded-rectangle silhouette of the pre-native poster chips.
        float chipTextH = chipFm.Bottom - chipFm.Top;
        float chipH = chipTextH + chipPadY * 2f;
        float chipRadius = Math.Min(Math.Clamp(5.5f * s, 3f, 8f) * d, chipH * 0.30f);

        // Compute badge visibility first (needed for left-chip push-down rule)
        bool isAiringExtra = string.Equals(_data.BadgeExtra?.Trim(), "Airing now", StringComparison.OrdinalIgnoreCase);
        bool hasBadgeAccent = !string.IsNullOrWhiteSpace(_data.BadgeAccent);
        bool hasBadgeMain = !string.IsNullOrWhiteSpace(_data.BadgeMain);
        bool hasBadgeExtraTop = !string.IsNullOrWhiteSpace(_data.BadgeExtra) && !isAiringExtra;
        bool hasBadge = hasBadgeAccent || hasBadgeMain || hasBadgeExtraTop;

        bool hasScore = !string.IsNullOrWhiteSpace(_data.ScoreTag);
        bool hasPersonal = !string.IsNullOrWhiteSpace(_data.PersonalScoreTag);
        bool hasBothScores = hasScore && hasPersonal;

        // 4. Top-left chip stack (Type, Score | Personal, Season)
        bool pushDown = s < 1.15f && hasBadge && hasBothScores && string.IsNullOrWhiteSpace(_data.TypeTag);
        float leftTop = pushDown ? sideMargin + 22f * s * d : sideMargin;
        float cy = leftTop;
        if (!string.IsNullOrWhiteSpace(_data.TypeTag))
        {
            DrawSimpleChip(canvas, sideMargin, cy, _data.TypeTag, accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, text, fill);
            cy += chipH + chipSpacing;
        }
        if (hasScore || hasPersonal)
        {
            DrawScoreChip(canvas, sideMargin, cy, _data.ScoreTag, _data.PersonalScoreTag, accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, s, d, text, fill);
            cy += chipH + chipSpacing;
        }
        if (!string.IsNullOrWhiteSpace(_data.SeasonTag))
        {
            DrawSimpleChip(canvas, sideMargin, cy, _data.SeasonTag, accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, text, fill);
        }

        // 5. Top-right counter badge pill
        if (hasBadge)
        {
            DrawBadgePill(canvas, w - sideMargin, sideMargin,
                hasBadgeAccent ? _data.BadgeAccent : null,
                hasBadgeMain ? _data.BadgeMain : null,
                hasBadgeExtraTop ? _data.BadgeExtra : null,
                accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, d, text, fill);
        }

        // 6. Quick +/- episode/chapter buttons (flush bottom-right)
        _hasPlusHit = false;
        _hasMinusHit = false;
        float quickTotalW = 0f;
        float quickMaxH = 0f;
        var stepMode = Settings.PosterQuickStepMode;
        if (_data.QuickStepEnabled && stepMode > 0 && _data.IsOnMyList)
        {
            bool showPlus = _data.CanPlus;
            bool showMinus = (stepMode == 2 || stepMode == 3) && _data.CanMinus;
            if (showPlus || showMinus)
            {
                float largeSize = 32f * s * d;
                float largeFont = 14f * s * d;
                float smallSize = 24f * s * d;
                float smallFont = 11f * s * d;
                float equalSize = 28f * s * d;
                float equalFont = 12.5f * s * d;
                float btnTopRad = 8f * d;

                if (showPlus && showMinus)
                {
                    float mSize = stepMode == 2 ? smallSize : equalSize;
                    float mFont = stepMode == 2 ? smallFont : equalFont;
                    float pSize = stepMode == 2 ? largeSize : equalSize;
                    float pFont = stepMode == 2 ? largeFont : equalFont;

                    _plusRect.Set(w - pSize, posterH - pSize, w, posterH);
                    _minusRect.Set(w - pSize - mSize, posterH - mSize, w - pSize, posterH);

                    DrawCornerButton(canvas, _minusRect, NativePosterDrawHelper.ChipBgArgb, btnTopRad, 0f, "\uf068", mFont);
                    DrawCornerButton(canvas, _plusRect, accentArgb, stepMode == 2 ? btnTopRad : 0f, cornerPx, "\uf067", pFont);
                    _hasMinusHit = true;
                    _hasPlusHit = true;
                    quickTotalW = mSize + pSize;
                    quickMaxH = Math.Max(mSize, pSize);
                }
                else if (showPlus)
                {
                    float pSize = stepMode == 3 ? equalSize : largeSize;
                    float pFont = stepMode == 3 ? equalFont : largeFont;
                    _plusRect.Set(w - pSize, posterH - pSize, w, posterH);
                    DrawCornerButton(canvas, _plusRect, accentArgb, btnTopRad, cornerPx, "\uf067", pFont);
                    _hasPlusHit = true;
                    quickTotalW = pSize;
                    quickMaxH = pSize;
                }
                else
                {
                    float mSize = stepMode == 2 ? largeSize : equalSize;
                    float mFont = stepMode == 2 ? largeFont : equalFont;
                    _minusRect.Set(w - mSize, posterH - mSize, w, posterH);
                    DrawCornerButton(canvas, _minusRect, NativePosterDrawHelper.ChipBgArgb, btnTopRad, cornerPx, "\uf068", mFont);
                    _hasMinusHit = true;
                    quickTotalW = mSize;
                    quickMaxH = mSize;
                }
            }
        }

        // 7. Progress bar along bottom of poster (left of quick-step buttons)
        if (_data.ShowProgress && _data.ProgressFraction > 0)
        {
            float barH = 3f * d;
            float availW = Math.Max(0f, w - quickTotalW);
            float filledW = (float)(availW * Math.Clamp(_data.ProgressFraction, 0.0, 1.0));
            if (filledW > 0.5f)
            {
                fill.Color = new Color(accentArgb);
                _tempRect.Set(0f, posterH - barH, filledW, posterH);
                canvas.DrawRect(_tempRect, fill);
            }
        }

        // Restore text paint font for remaining chips
        text.SetTypeface(NativePosterDrawHelper.InterBold);
        text.TextSize = chipFontPx;

        // 8. Bottom-left Rank / Airing chips
        string airText = !string.IsNullOrWhiteSpace(_data.BottomAirTag)
            ? _data.BottomAirTag
            : (isAiringExtra ? "● Airing now" : null);
        bool hasRank = !string.IsNullOrWhiteSpace(_data.RankTag);
        bool hasAir = !string.IsNullOrWhiteSpace(airText);
        if (hasRank || hasAir)
        {
            float titleH = 32f * s * d;
            float bottomOffset;
            if (titleBelow)
            {
                bool hasTwoQuick = _data.QuickStepEnabled && stepMode >= 2;
                bottomOffset = hasTwoQuick ? 32f * s * d + sideMargin : sideMargin;
            }
            else
            {
                bottomOffset = titleH + sideMargin;
            }

            float bx = sideMargin;
            float by = posterH - bottomOffset - chipH;
            if (hasRank)
            {
                float rw = DrawSimpleChip(canvas, bx, by, _data.RankTag, accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, text, fill);
                bx += rw + chipSpacing;
            }
            if (hasAir)
            {
                DrawSimpleChip(canvas, bx, by, airText, accentArgb, chipPadX, chipPadY, chipRadius, chipH, chipFm, text, fill);
            }
        }

        // 9. Bottom-right Tag / Note icons
        bool showTag = _data.IndicatorsVisible && _data.TagsPresent && Settings.ShowPosterTags;
        bool showNote = _data.IndicatorsVisible && _data.NotePresent && Settings.ShowPosterNotes;
        if (showTag || showNote)
        {
            float bottom;
            if (_hasPlusHit || _hasMinusHit)
            {
                float baseH = titleBelow ? quickMaxH : Math.Max(quickMaxH, 32f * s * d);
                bottom = baseH + sideMargin;
            }
            else if (!titleBelow)
            {
                bottom = 32f * s * d + sideMargin;
            }
            else
            {
                bottom = sideMargin;
            }

            text.SetTypeface(NativePosterDrawHelper.FontAwesome);
            text.TextSize = 12f * s * d;
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
            var iconFm = text.GetFontMetrics();
            float iconBaseline = posterH - bottom - iconFm.Descent;
            float ix = w - sideMargin;
            float iconGap = 6f * d;

            if (showNote)
            {
                float nw = text.MeasureText("\uf249");
                ix -= nw;
                canvas.DrawText("\uf249", ix, iconBaseline, text);
                ix -= iconGap;
            }
            if (showTag)
            {
                float tw = text.MeasureText("\uf02b");
                ix -= tw;
                canvas.DrawText("\uf02b", ix, iconBaseline, text);
            }
        }

        // 10. Title (either overlaid at bottom of poster or below poster)
        if (_data.TitleOverlay && !string.IsNullOrWhiteSpace(_data.Title))
        {
            float titleFontPx = (titleBelow ? 11.5f : 11f) * s * d;
            text.SetTypeface(NativePosterDrawHelper.InterRegular);
            text.TextSize = titleFontPx;
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);

            float padLeft = titleBelow ? 3f * d : sideMargin;
            float padRight = titleBelow
                ? 3f * d
                : ((_hasPlusHit || _hasMinusHit) ? quickTotalW + 6f * d : sideMargin);
            float maxTextW = Math.Max(1f, w - padLeft - padRight);
            int maxWidthInt = (int)Math.Round(maxTextW);

            if (!string.Equals(_cachedTitleText, _data.Title, StringComparison.Ordinal) ||
                _cachedTitleWidthPx != maxWidthInt ||
                _cachedTitleBelow != titleBelow ||
                Math.Abs(_cachedTitleScale - s) > 0.01f)
            {
                _cachedTitleText = _data.Title;
                _cachedTitleWidthPx = maxWidthInt;
                _cachedTitleBelow = titleBelow;
                _cachedTitleScale = s;
                NativePosterDrawHelper.WrapTwoLines(_data.Title, text, maxTextW, out _titleLine1, out _titleLine2);
            }

            var tFm = text.GetFontMetrics();
            float lineH = (tFm.Descent - tFm.Ascent) * (titleBelow ? 1.15f : 1.08f);
            bool center = _data.CenterTitle;
            text.TextAlign = center ? Paint.Align.Center : Paint.Align.Left;
            float tx = center ? padLeft + maxTextW * 0.5f : padLeft;

            if (titleBelow)
            {
                float topY = posterH + 5f * s * d;
                float baseline1 = topY - tFm.Ascent;
                if (_titleLine1 != null)
                    canvas.DrawText(_titleLine1, tx, baseline1, text);
                if (_titleLine2 != null)
                    canvas.DrawText(_titleLine2, tx, baseline1 + lineH, text);
            }
            else
            {
                float bottomMargin = 4f * s * d;
                if (_titleLine2 != null)
                {
                    float baseline2 = posterH - bottomMargin - tFm.Descent;
                    canvas.DrawText(_titleLine1, tx, baseline2 - lineH, text);
                    canvas.DrawText(_titleLine2, tx, baseline2, text);
                }
                else if (_titleLine1 != null)
                {
                    float baseline1 = posterH - bottomMargin - tFm.Descent;
                    canvas.DrawText(_titleLine1, tx, baseline1, text);
                }
            }
            text.TextAlign = Paint.Align.Left;
        }
    }

    private float DrawSimpleChip(
        Canvas canvas,
        float x,
        float y,
        string label,
        int bgArgb,
        float padX,
        float padY,
        float radius,
        float chipH,
        Paint.FontMetrics fm,
        Paint textPaint,
        Paint fillPaint)
    {
        float tw = textPaint.MeasureText(label);
        float cw = tw + padX * 2f;
        _tempRect.Set(x, y, x + cw, y + chipH);
        fillPaint.Color = new Color(bgArgb);
        canvas.DrawRoundRect(_tempRect, radius, radius, fillPaint);

        textPaint.Color = new Color(NativePosterDrawHelper.WhiteArgb);
        float baseline = y + (chipH - (fm.Descent - fm.Ascent)) * 0.5f - fm.Ascent;
        canvas.DrawText(label, x + padX, baseline, textPaint);
        return cw;
    }

    private void DrawScoreChip(
        Canvas canvas,
        float x,
        float y,
        string globalScore,
        string personalScore,
        int bgArgb,
        float padX,
        float padY,
        float radius,
        float chipH,
        Paint.FontMetrics fm,
        float s,
        float d,
        Paint textPaint,
        Paint fillPaint)
    {
        bool hasG = !string.IsNullOrWhiteSpace(globalScore);
        bool hasP = !string.IsNullOrWhiteSpace(personalScore);
        float gap = 4f * d;
        float iconGap = 2f * d;
        float divW = 1f * d;

        float gw = hasG ? textPaint.MeasureText(globalScore) : 0f;
        float pw = 0f;
        float iw = 0f;
        if (hasP)
        {
            textPaint.SetTypeface(NativePosterDrawHelper.FontAwesome);
            textPaint.TextSize = 8f * s * d;
            iw = textPaint.MeasureText("\uf007");
            textPaint.SetTypeface(NativePosterDrawHelper.InterBold);
            textPaint.TextSize = 9f * s * d;
            pw = textPaint.MeasureText(personalScore);
        }

        float contentW = 0f;
        if (hasG) contentW += gw;
        if (hasG && hasP) contentW += gap + divW + gap;
        if (hasP) contentW += iw + iconGap + pw;

        _tempRect.Set(x, y, x + contentW + padX * 2f, y + chipH);
        fillPaint.Color = new Color(bgArgb);
        canvas.DrawRoundRect(_tempRect, radius, radius, fillPaint);

        float cx = x + padX;
        float baseline = y + (chipH - (fm.Descent - fm.Ascent)) * 0.5f - fm.Ascent;
        textPaint.Color = new Color(NativePosterDrawHelper.WhiteArgb);

        if (hasG)
        {
            canvas.DrawText(globalScore, cx, baseline, textPaint);
            cx += gw;
        }
        if (hasG && hasP)
        {
            cx += gap;
            float divH = Math.Min(9f * d, chipH - 4f * d);
            float divTop = y + (chipH - divH) * 0.5f;
            fillPaint.Color = new Color(NativePosterDrawHelper.SeparatorArgb);
            canvas.DrawRect(cx, divTop, cx + divW, divTop + divH, fillPaint);
            cx += divW + gap;
        }
        if (hasP)
        {
            textPaint.SetTypeface(NativePosterDrawHelper.FontAwesome);
            textPaint.TextSize = 8f * s * d;
            var ifm = textPaint.GetFontMetrics();
            float iconBase = y + (chipH - (ifm.Descent - ifm.Ascent)) * 0.5f - ifm.Ascent;
            canvas.DrawText("\uf007", cx, iconBase, textPaint);
            cx += iw + iconGap;

            textPaint.SetTypeface(NativePosterDrawHelper.InterBold);
            textPaint.TextSize = 9f * s * d;
            canvas.DrawText(personalScore, cx, baseline, textPaint);
        }
    }

    private void DrawBadgePill(
        Canvas canvas,
        float rightX,
        float y,
        string accentText,
        string mainText,
        string extraText,
        int bgArgb,
        float padX,
        float padY,
        float radius,
        float chipH,
        Paint.FontMetrics fm,
        float d,
        Paint textPaint,
        Paint fillPaint)
    {
        float gap = 4f * d;
        float divW = 1f * d;
        bool hasA = !string.IsNullOrEmpty(accentText);
        bool hasM = !string.IsNullOrEmpty(mainText);
        bool hasE = !string.IsNullOrEmpty(extraText);
        bool showSep = hasE && (hasA || hasM);

        float aw = hasA ? textPaint.MeasureText(accentText) : 0f;
        float mw = hasM ? textPaint.MeasureText(mainText) : 0f;
        float ew = hasE ? textPaint.MeasureText(extraText) : 0f;

        float contentW = 0f;
        if (hasA) contentW += aw;
        if (hasA && hasM) contentW += gap;
        if (hasM) contentW += mw;
        if (showSep) contentW += gap + divW + gap;
        if (hasE) contentW += ew;

        float leftX = rightX - (contentW + padX * 2f);
        _tempRect.Set(leftX, y, rightX, y + chipH);
        fillPaint.Color = new Color(bgArgb);
        canvas.DrawRoundRect(_tempRect, radius, radius, fillPaint);

        float cx = leftX + padX;
        float baseline = y + (chipH - (fm.Descent - fm.Ascent)) * 0.5f - fm.Ascent;
        textPaint.Color = new Color(NativePosterDrawHelper.WhiteArgb);

        if (hasA)
        {
            canvas.DrawText(accentText, cx, baseline, textPaint);
            cx += aw;
            if (hasM) cx += gap;
        }
        if (hasM)
        {
            canvas.DrawText(mainText, cx, baseline, textPaint);
            cx += mw;
        }
        if (showSep)
        {
            cx += gap;
            float divH = Math.Min(10f * d, chipH - 4f * d);
            float divTop = y + (chipH - divH) * 0.5f;
            fillPaint.Color = new Color(NativePosterDrawHelper.SeparatorArgb);
            canvas.DrawRect(cx, divTop, cx + divW, divTop + divH, fillPaint);
            cx += divW + gap;
        }
        if (hasE)
        {
            canvas.DrawText(extraText, cx, baseline, textPaint);
        }
    }

    private void DrawCornerButton(
        Canvas canvas,
        RectF rect,
        int bgArgb,
        float topLeftRadius,
        float bottomRightRadius,
        string iconGlyph,
        float iconFontPx)
    {
        var fill = NativePosterDrawHelper.FillPaint;
        fill.Color = new Color(bgArgb);
        if (topLeftRadius > 0.5f || bottomRightRadius > 0.5f)
        {
            _quickPath.Reset();
            _quickRadii[0] = topLeftRadius;
            _quickRadii[1] = topLeftRadius;
            _quickRadii[2] = 0f;
            _quickRadii[3] = 0f;
            _quickRadii[4] = bottomRightRadius;
            _quickRadii[5] = bottomRightRadius;
            _quickRadii[6] = 0f;
            _quickRadii[7] = 0f;
            _quickPath.AddRoundRect(rect, _quickRadii, Path.Direction.Cw);
            canvas.DrawPath(_quickPath, fill);
        }
        else
        {
            canvas.DrawRect(rect, fill);
        }

        var text = NativePosterDrawHelper.TextPaint;
        text.SetTypeface(NativePosterDrawHelper.FontAwesome);
        text.TextSize = iconFontPx;
        text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
        text.TextAlign = Paint.Align.Center;
        var fm = text.GetFontMetrics();
        float baseline = rect.Top + (rect.Height() - (fm.Descent - fm.Ascent)) * 0.5f - fm.Ascent;
        canvas.DrawText(iconGlyph, rect.CenterX(), baseline, text);
        text.TextAlign = Paint.Align.Left;
    }

    public override bool OnTouchEvent(MotionEvent e)
    {
        if (e == null)
            return false;
        _gestureDetector.OnTouchEvent(e);
        return true;
    }

    public bool OnDown(MotionEvent e) => true;

    public bool OnFling(MotionEvent e1, MotionEvent e2, float velocityX, float velocityY) => false;

    public void OnLongPress(MotionEvent e)
    {
        if (_data.Tag == null)
            return;
        try { PerformHapticFeedback(FeedbackConstants.LongPress); } catch { }
        _onLongPress?.Invoke(_data.Tag);
    }

    public bool OnScroll(MotionEvent e1, MotionEvent e2, float distanceX, float distanceY) => false;

    public void OnShowPress(MotionEvent e) { }

    public bool OnSingleTapUp(MotionEvent e)
    {
        if (e == null || _data.Tag == null)
            return false;
        float x = e.GetX();
        float y = e.GetY();

        if (_hasPlusHit && _plusRect.Contains(x, y))
        {
            if (_data.Vm?.IncrementWatchedCommand?.CanExecute(null) == true)
                _data.Vm.IncrementWatchedCommand.Execute(null);
            return true;
        }
        if (_hasMinusHit && _minusRect.Contains(x, y))
        {
            if (_data.Vm?.DecrementWatchedCommand?.CanExecute(null) == true)
                _data.Vm.DecrementWatchedCommand.Execute(null);
            return true;
        }

        _onTap?.Invoke(_data.Tag);
        return true;
    }
}
#endif

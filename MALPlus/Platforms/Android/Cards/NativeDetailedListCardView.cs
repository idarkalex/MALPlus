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
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Platforms.Android.Cards;

/// <summary>
///     Single-view hardware-accelerated Canvas row for Android detailed list mode.
///     Replaces AnimeDetailedListCard's nested MAUI Border/Grid/Label tree while keeping
///     identical visuals, status picker, episode prompt and +/- stepper hit zones.
/// </summary>
internal sealed class NativeDetailedListCardView : global::Android.Views.View, GestureDetector.IOnGestureListener
{
    private readonly float _density;
    private readonly GestureDetector _gestureDetector;
    private readonly Action<object> _onTap;
    private readonly Action<object> _onLongPress;

    private AnimeItemViewModel _vm;
    private string _appliedPosterUrl;
    private int _posterSeq;
    private Bitmap _bitmap;
    private BitmapShader _bitmapShader;
    private Bitmap _shaderBitmap;
    private readonly Matrix _shaderMatrix = new();
    private readonly Paint _bitmapPaint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Path _clipPath = new();

    private readonly RectF _cardRect = new();
    private readonly RectF _posterRect = new();
    private readonly RectF _tempRect = new();
    private readonly RectF _statusRect = new();
    private readonly RectF _stepperRect = new();
    private readonly RectF _minusRect = new();
    private readonly RectF _progressRect = new();
    private readonly RectF _plusRect = new();

    private bool _hasStatusHit;
    private bool _hasStepperHit;
    private bool _canPlus;
    private bool _canMinus;

    private string _cachedTitle;
    private int _cachedTitleWidth = -1;
    private string _titleLine1;
    private string _titleLine2;
    private float _lastPosterW;
    private float _lastPosterH;

    public NativeDetailedListCardView(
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

    public int DesiredHeightPx => (int)Math.Round(154f * _density); // 144dp card + 5dp top + 5dp bottom

    public void Bind(AnimeItemViewModel vm)
    {
        if (!ReferenceEquals(_vm, vm))
        {
            UnsubscribeVm();
            _vm = vm;
            if (_vm != null)
                _vm.PropertyChanged += OnVmPropertyChanged;
        }

        var url = vm?.ImgUrl;
        if (!string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal))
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

    public void Unbind()
    {
        UnsubscribeVm();
        _posterSeq++;
        _appliedPosterUrl = null;
        _bitmap = null;
        _shaderBitmap = null;
        _bitmapShader = null;
        _bitmapPaint.SetShader(null);
        _vm = null;
        _cachedTitle = null;
        _hasStatusHit = false;
        _hasStepperHit = false;
    }

    public void RefreshStyle()
    {
        _cachedTitle = null;
        Invalidate();
    }

    private void DetachVmSubscription()
    {
        if (_vm != null)
            _vm.PropertyChanged -= OnVmPropertyChanged;
    }

    private void UnsubscribeVm()
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = null;
        }
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (Microsoft.Maui.ApplicationModel.MainThread.IsMainThread)
            Invalidate();
        else
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(Invalidate);
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        DetachVmSubscription();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
            Invalidate();
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        int w = Width;
        int h = Height;
        var vm = _vm;
        if (w <= 0 || h <= 0 || vm == null)
            return;

        float d = _density;
        float marginX = 12f * d;
        float marginY = 5f * d;
        float cardRadius = 12f * d;
        float posterW = 88f * d;

        _cardRect.Set(marginX, marginY, w - marginX, h - marginY);
        float cardH = _cardRect.Height();
        _posterRect.Set(_cardRect.Left, _cardRect.Top, _cardRect.Left + posterW, _cardRect.Bottom);

        var fill = NativePosterDrawHelper.FillPaint;
        var stroke = NativePosterDrawHelper.StrokePaint;
        var text = NativePosterDrawHelper.TextPaint;

        int accentArgb = NativePosterDrawHelper.AccentArgb;
        int sheetArgb = NativePosterDrawHelper.SheetArgb;
        int bgArgb = NativePosterDrawHelper.BackgroundArgb;
        int borderArgb = NativePosterDrawHelper.BorderArgb;
        int chipBgArgb = NativePosterDrawHelper.ChipBgArgb;
        int chipTextArgb = NativePosterDrawHelper.ChipTextArgb;

        // Card fill
        fill.Color = new Color(sheetArgb);
        canvas.DrawRoundRect(_cardRect, cardRadius, cardRadius, fill);

        // Clip rounded card for poster + bottom progress bar
        int saveCount = canvas.Save();
        _clipPath.Reset();
        _clipPath.AddRoundRect(_cardRect, cardRadius, cardRadius, Path.Direction.Cw);
        canvas.ClipPath(_clipPath);

        // Left poster placeholder
        fill.Color = new Color(bgArgb);
        canvas.DrawRoundRect(_posterRect, cardRadius, cardRadius, fill);

        // Left poster bitmap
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
            if (Math.Abs(_lastPosterW - posterW) > 0.5f || Math.Abs(_lastPosterH - cardH) > 0.5f)
            {
                _lastPosterW = posterW;
                _lastPosterH = cardH;
                NativePosterDrawHelper.UpdateAspectFillMatrix(_shaderMatrix, bmp.Width, bmp.Height, posterW, cardH);
                _bitmapShader.SetLocalMatrix(_shaderMatrix);
            }
            canvas.Save();
            canvas.Translate(_posterRect.Left, _posterRect.Top);
            _tempRect.Set(0f, 0f, posterW, cardH);
            canvas.DrawRoundRect(_tempRect, cardRadius, cardRadius, _bitmapPaint);
            canvas.Restore();
        }

        // Right content area
        float contentLeft = _posterRect.Right + 12f * d;
        float contentRight = _cardRect.Right - 12f * d;
        float contentW = Math.Max(1f, contentRight - contentLeft);
        float cy = _cardRect.Top + 10f * d;

        // 1. Title (2 lines)
        text.SetTypeface(NativePosterDrawHelper.InterBold);
        text.TextSize = 14.5f * d;
        text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
        int cwInt = (int)Math.Round(contentW);
        var titleStr = vm.Title ?? string.Empty;
        if (!string.Equals(_cachedTitle, titleStr, StringComparison.Ordinal) || _cachedTitleWidth != cwInt)
        {
            _cachedTitle = titleStr;
            _cachedTitleWidth = cwInt;
            NativePosterDrawHelper.WrapTwoLines(titleStr, text, contentW, out _titleLine1, out _titleLine2);
        }
        var tFm = text.GetFontMetrics();
        float tLineH = (tFm.Descent - tFm.Ascent) * 1.12f;
        if (_titleLine1 != null)
        {
            canvas.DrawText(_titleLine1, contentLeft, cy - tFm.Ascent, text);
            cy += tLineH;
        }
        if (_titleLine2 != null)
        {
            canvas.DrawText(_titleLine2, contentLeft, cy - tFm.Ascent, text);
            cy += tLineH;
        }
        cy += 5f * d;

        // 2. Chips row (Format, Global|Personal Score, Air)
        float chipFontPx = 10f * d;
        float chipPadX = 7f * d;
        float chipPadY = 2f * d;
        float chipGap = 5f * d;
        text.SetTypeface(NativePosterDrawHelper.InterBold);
        text.TextSize = chipFontPx;
        var cFm = text.GetFontMetrics();
        float chipH = (cFm.Descent - cFm.Ascent) + chipPadY * 2f;
        float chipRadius = Math.Min(6f * d, chipH * 0.30f);
        float cx = contentLeft;

        var fmt = vm.DetailedFormatTag;
        if (!string.IsNullOrWhiteSpace(fmt))
        {
            float cw = text.MeasureText(fmt) + chipPadX * 2f;
            if (cx + cw <= contentRight + 1f)
            {
                _tempRect.Set(cx, cy, cx + cw, cy + chipH);
                fill.Color = new Color(accentArgb);
                canvas.DrawRoundRect(_tempRect, chipRadius, chipRadius, fill);
                text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
                canvas.DrawText(fmt, cx + chipPadX, cy + chipPadY - cFm.Ascent, text);
                cx += cw + chipGap;
            }
        }

        if (vm.HasAnyScore)
        {
            bool hasG = vm.HasGlobalScore;
            bool hasP = vm.HasMyScore;
            string gTxt = hasG ? $"★ {vm.GlobalScoreBind}" : null;
            string pTxt = hasP ? $"{vm.MyScore:0.#}" : null;
            float gw = hasG ? text.MeasureText(gTxt) : 0f;
            float pw = 0f, iw = 0f;
            if (hasP)
            {
                text.SetTypeface(NativePosterDrawHelper.FontAwesome);
                text.TextSize = 9f * d;
                iw = text.MeasureText("\uf007");
                text.SetTypeface(NativePosterDrawHelper.InterBold);
                text.TextSize = chipFontPx;
                pw = text.MeasureText(pTxt);
            }
            float inside = 0f;
            if (hasG) inside += gw;
            if (hasG && hasP) inside += 5f * d + 1f * d + 5f * d;
            if (hasP) inside += iw + 3f * d + pw;
            float cw = inside + chipPadX * 2f;

            _tempRect.Set(cx, cy, cx + cw, cy + chipH);
            fill.Color = new Color(accentArgb);
            canvas.DrawRoundRect(_tempRect, chipRadius, chipRadius, fill);
            float tx = cx + chipPadX;
            float baseline = cy + chipPadY - cFm.Ascent;
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
            if (hasG)
            {
                canvas.DrawText(gTxt, tx, baseline, text);
                tx += gw;
            }
            if (hasG && hasP)
            {
                tx += 5f * d;
                fill.Color = new Color(NativePosterDrawHelper.SeparatorArgb);
                float divH = Math.Min(10f * d, chipH - 4f * d);
                canvas.DrawRect(tx, cy + (chipH - divH) * 0.5f, tx + 1f * d, cy + (chipH + divH) * 0.5f, fill);
                tx += 6f * d;
            }
            if (hasP)
            {
                text.SetTypeface(NativePosterDrawHelper.FontAwesome);
                text.TextSize = 9f * d;
                var ifm = text.GetFontMetrics();
                canvas.DrawText("\uf007", tx, cy + (chipH - (ifm.Descent - ifm.Ascent)) * 0.5f - ifm.Ascent, text);
                tx += iw + 3f * d;
                text.SetTypeface(NativePosterDrawHelper.InterBold);
                text.TextSize = chipFontPx;
                canvas.DrawText(pTxt, tx, baseline, text);
            }
            cx += cw + chipGap;
        }

        var air = vm.DetailedAirTag;
        if (!string.IsNullOrWhiteSpace(air))
        {
            float cw = text.MeasureText(air) + chipPadX * 2f;
            if (cx + cw <= contentRight + 4f)
            {
                _tempRect.Set(cx, cy, cx + cw, cy + chipH);
                fill.Color = new Color(accentArgb);
                canvas.DrawRoundRect(_tempRect, chipRadius, chipRadius, fill);
                text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
                canvas.DrawText(air, cx + chipPadX, cy + chipPadY - cFm.Ascent, text);
            }
        }
        cy += chipH + 5f * d;

        // 3. Notes/tags row
        if (vm.HasTagsOrNote)
        {
            float nx = contentLeft;
            text.Color = new Color(chipTextArgb);
            text.SetTypeface(NativePosterDrawHelper.FontAwesome);
            if (vm.HasNote)
            {
                text.TextSize = 11f * d;
                var nfm = text.GetFontMetrics();
                canvas.DrawText("\uf249", nx, cy - nfm.Ascent, text);
                nx += text.MeasureText("\uf249") + 5f * d;
            }
            text.TextSize = 9.5f * d;
            var tagFm = text.GetFontMetrics();
            canvas.DrawText("\uf02b", nx, cy - tagFm.Ascent, text);
            nx += text.MeasureText("\uf02b") + 5f * d;

            if (!string.IsNullOrWhiteSpace(vm.Notes))
            {
                text.SetTypeface(NativePosterDrawHelper.InterRegular);
                text.TextSize = 11f * d;
                var txtFm = text.GetFontMetrics();
                var noteLine = NativePosterDrawHelper.EllipsizeSingleLine(vm.Notes, text, Math.Max(0f, contentRight - nx));
                canvas.DrawText(noteLine, nx, cy - txtFm.Ascent, text);
            }
        }

        // 4. Bottom action row: status picker (left) + segmented stepper (right)
        _hasStatusHit = false;
        _hasStepperHit = false;
        float barReserve = 3f * d;
        float rowBottom = _cardRect.Bottom - barReserve - 10f * d;
        float btnH = 32f * d;
        float rowTop = rowBottom - btnH;
        float btnRadius = 8f * d;

        if (vm.IsOnMyList)
        {
            // Status pill
            var statusLabel = $"{vm.MyStatusBind} ▾";
            text.SetTypeface(NativePosterDrawHelper.InterBold);
            text.TextSize = 12f * d;
            var sFm = text.GetFontMetrics();
            float sw = text.MeasureText(statusLabel) + 18f * d;
            _statusRect.Set(contentLeft, rowTop, Math.Min(contentLeft + sw, contentRight - 100f * d), rowBottom);
            fill.Color = new Color(chipBgArgb);
            canvas.DrawRoundRect(_statusRect, btnRadius, btnRadius, fill);
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
            float sBase = rowTop + (btnH - (sFm.Descent - sFm.Ascent)) * 0.5f - sFm.Ascent;
            canvas.DrawText(statusLabel, _statusRect.Left + 9f * d, sBase, text);
            _hasStatusHit = true;

            // Segmented stepper (- | progress | +)
            _canPlus = vm.IncrementEpsVisibility && (vm.AllEpisodesFocused == 0 || vm.MyEpisodesFocused < vm.AllEpisodesFocused);
            _canMinus = vm.MyEpisodesFocused > 0;
            string progTxt = vm.LibraryBadgeMain ?? "0";
            text.SetTypeface(NativePosterDrawHelper.InterBold);
            text.TextSize = 11f * d;
            var pFm = text.GetFontMetrics();
            float progW = Math.Max(28f * d, text.MeasureText(progTxt) + 16f * d);
            float sideBtnW = 30f * d;
            float totalW = sideBtnW + progW + sideBtnW;

            _stepperRect.Set(contentRight - totalW, rowTop, contentRight, rowBottom);
            _minusRect.Set(_stepperRect.Left, rowTop, _stepperRect.Left + sideBtnW, rowBottom);
            _progressRect.Set(_minusRect.Right, rowTop, _minusRect.Right + progW, rowBottom);
            _plusRect.Set(_progressRect.Right, rowTop, _stepperRect.Right, rowBottom);

            // Outer stepper bg + clipped + fill
            int stSave = canvas.Save();
            _tempRect.Set(_stepperRect);
            var stClip = _clipPath;
            stClip.Reset();
            stClip.AddRoundRect(_stepperRect, btnRadius, btnRadius, Path.Direction.Cw);
            canvas.ClipPath(stClip);

            fill.Color = new Color(chipBgArgb);
            canvas.DrawRect(_stepperRect, fill);

            fill.Color = new Color(accentArgb);
            fill.Alpha = _canPlus ? 255 : 89;
            canvas.DrawRect(_plusRect, fill);
            fill.Alpha = 255;

            // '-' glyph
            text.SetTypeface(NativePosterDrawHelper.FontAwesome);
            text.TextSize = 11f * d;
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
            text.Alpha = _canMinus ? 255 : 89;
            text.TextAlign = Paint.Align.Center;
            var mFm = text.GetFontMetrics();
            canvas.DrawText("\uf068", _minusRect.CenterX(), rowTop + (btnH - (mFm.Descent - mFm.Ascent)) * 0.5f - mFm.Ascent, text);

            // Progress text
            text.SetTypeface(NativePosterDrawHelper.InterBold);
            text.TextSize = 11f * d;
            text.Color = new Color(accentArgb);
            text.Alpha = 255;
            canvas.DrawText(progTxt, _progressRect.CenterX(), rowTop + (btnH - (pFm.Descent - pFm.Ascent)) * 0.5f - pFm.Ascent, text);

            // '+' glyph
            text.SetTypeface(NativePosterDrawHelper.FontAwesome);
            text.TextSize = 13f * d;
            text.Color = new Color(NativePosterDrawHelper.WhiteArgb);
            text.Alpha = _canPlus ? 255 : 89;
            var plFm = text.GetFontMetrics();
            canvas.DrawText("\uf067", _plusRect.CenterX(), rowTop + (btnH - (plFm.Descent - plFm.Ascent)) * 0.5f - plFm.Ascent, text);
            text.Alpha = 255;
            text.TextAlign = Paint.Align.Left;

            canvas.RestoreToCount(stSave);

            stroke.Color = new Color(borderArgb);
            stroke.StrokeWidth = 1f * d;
            canvas.DrawRoundRect(_stepperRect, btnRadius, btnRadius, stroke);

            _hasStepperHit = true;
        }

        // 5. Bottom 3dp progress bar across entire card
        if (Settings.ShowPosterProgressBar)
        {
            int total = vm.AllEpisodesFocused;
            int watched = vm.MyEpisodesFocused;
            bool inProgress = total > 0 && watched > 0 && watched < total &&
                              (vm.MyStatus == AnimeStatus.Watching ||
                               vm.MyStatus == AnimeStatus.OnHold ||
                               vm.MyStatus == AnimeStatus.Dropped);
            if (inProgress)
            {
                float frac = Math.Clamp((float)watched / total, 0f, 1f);
                fill.Color = new Color(accentArgb);
                canvas.DrawRect(_cardRect.Left, _cardRect.Bottom - 3f * d, _cardRect.Left + _cardRect.Width() * frac, _cardRect.Bottom, fill);
            }
        }

        canvas.RestoreToCount(saveCount);

        // Card outer 1dp border stroke
        stroke.Color = new Color(borderArgb);
        stroke.StrokeWidth = 1f * d;
        canvas.DrawRoundRect(_cardRect, cardRadius, cardRadius, stroke);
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
        if (_vm == null)
            return;
        try { PerformHapticFeedback(FeedbackConstants.LongPress); } catch { }
        _onLongPress?.Invoke(_vm);
    }

    public bool OnScroll(MotionEvent e1, MotionEvent e2, float distanceX, float distanceY) => false;

    public void OnShowPress(MotionEvent e) { }

    public bool OnSingleTapUp(MotionEvent e)
    {
        if (e == null || _vm == null)
            return false;
        float x = e.GetX();
        float y = e.GetY();

        if (_hasStatusHit && _statusRect.Contains(x, y))
        {
            _ = AnimeDetailedListCard.ShowStatusPickerAsync(_vm);
            return true;
        }
        if (_hasStepperHit)
        {
            if (_minusRect.Contains(x, y))
            {
                if (_canMinus && _vm.DecrementWatchedCommand?.CanExecute(null) == true)
                    _vm.DecrementWatchedCommand.Execute(null);
                return true;
            }
            if (_plusRect.Contains(x, y))
            {
                if (_canPlus && _vm.IncrementWatchedCommand?.CanExecute(null) == true)
                    _vm.IncrementWatchedCommand.Execute(null);
                return true;
            }
            if (_progressRect.Contains(x, y))
            {
                _ = AnimeDetailedListCard.ShowProgressPromptAsync(_vm);
                return true;
            }
        }

        _onTap?.Invoke(_vm);
        return true;
    }
}
#endif

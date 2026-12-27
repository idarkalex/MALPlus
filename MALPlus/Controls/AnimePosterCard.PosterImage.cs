using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using MALPlus.Converters;
using MALPlus.Models.Enums;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class AnimePosterCard
{
    private static void OnPosterUrlChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((AnimePosterCard)bindable).UpdatePosterImage(newValue as string);
    }

    private bool _posterRequestedWithHandler;

    private void OnPosterImageHandlerChanged(object sender, EventArgs e)
    {
        if (PosterImage?.Handler?.PlatformView == null)
            return;
        if (_posterRequestedWithHandler)
            return;
        if ((IsStandalone || BindingContext != null) && !string.IsNullOrWhiteSpace(PosterUrl))
            UpdatePosterImage(PosterUrl, force: true);
    }

    private void UpdatePosterImage(string url, bool force = false)
    {
        if (!force && string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal))
            return;

        var seq = ++_posterLoadSeq;
        _appliedPosterUrl = url;
        _posterRequestedWithHandler = PosterImage?.Handler?.PlatformView != null;
        if (string.IsNullOrWhiteSpace(url))
        {
            if (PosterImage.Source != null)
                PosterImage.Source = null;
#if ANDROID
            if (PosterImage.Handler?.PlatformView is Android.Widget.ImageView clearIv)
                clearIv.SetImageDrawable(null);
#endif
            return;
        }

#if ANDROID
        if (MALPlus.Services.AndroidPosterThumbnailCache.Apply(
                PosterImage,
                url,
                () => _posterLoadSeq == seq && string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal)))
        {
            return;
        }
#endif
        if (PosterImage.Source != null)
            PosterImage.Source = null;
        PosterImage.Source = PosterImageConverter.Convert(url, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;
    }

    protected override void OnBindingContextChanged()
    {
#if DEBUG
        var bindSw = System.Diagnostics.Stopwatch.StartNew();
        try { OnBindingContextChangedCore(); }
        finally
        {
            var ms = bindSw.ElapsedMilliseconds;
            BindCalls++;
            BindMsTotal += ms;
            if (ms > 4)
                AppLog.Warn("Perf", $"poster-bind {ms}ms");
        }
#else
        OnBindingContextChangedCore();
#endif
    }

    // Aggregate bind cost across every card instance, dumped by AnimePosterGrid's
    // scroll-settle summary. Individual binds are <4ms; the question is the sum.
    internal static long BindCalls;
    internal static long BindMsTotal;

    private void OnBindingContextChangedCore()
    {
        if (!IsStandalone && !ReferenceEquals(_lastBindingContext, BindingContext))
        {
            _lastBindingContext = BindingContext;
            _posterLoadSeq++;
            _appliedPosterUrl = null;
            _posterRequestedWithHandler = false;
            if (BindingContext == null)
            {
                if (PosterImage.Source != null)
                    PosterImage.Source = null;
#if ANDROID
                if (PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
                    iv.SetImageDrawable(null);
#endif
            }
        }

        base.OnBindingContextChanged();

        if (_subscribedItemVm != null)
        {
            _subscribedItemVm.PropertyChanged -= OnItemVmPropertyChanged;
            _subscribedItemVm = null;
        }

        if (BindingContext is AnimeItemViewModel itemVm)
        {
            _subscribedItemVm = itemVm;
            _subscribedItemVm.PropertyChanged += OnItemVmPropertyChanged;
        }

        UpdateQuickStepButtons();
        UpdateProgressBar();
        UpdateLeftChipsPosition();
        UpdateTopRightBadgesVisibility();
        UpdateIndicatorsPosition();

        if (IsStandalone)
            return;

        if (BindingContext != null)
        {
            _hadNonNullBindingContext = true;
            // If the recycled card rebinds to an item whose PosterUrl matches
            // the surviving property value, OnPosterUrlChanged does not fire.
            // Reapply explicitly because _appliedPosterUrl was cleared above.
            if (_appliedPosterUrl == null && !string.IsNullOrWhiteSpace(PosterUrl))
                UpdatePosterImage(PosterUrl, force: true);
            return;
        }

        // Only reset recycled DataTemplate cards returning to the pool; standalone cards never had
        // an item BindingContext and keep their explicit PosterUrl.
        if (_hadNonNullBindingContext)
        {
            _hadNonNullBindingContext = false;
            _posterLoadSeq++;
            _appliedPosterUrl = null;
            if (PosterImage.Source != null)
                PosterImage.Source = null;
#if ANDROID
            if (PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
                iv.SetImageDrawable(null);
#endif
        }
    }

    private void OnItemVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnimeItemViewModel.MyEpisodes) ||
            e.PropertyName == nameof(AnimeItemViewModel.IncrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.DecrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.MyStatus) ||
            e.PropertyName == nameof(AnimeItemViewModel.IsOnMyList) ||
            e.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain))
        {
            if (MainThread.IsMainThread)
            {
                UpdateQuickStepButtons();
                UpdateProgressBar();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    UpdateQuickStepButtons();
                    UpdateProgressBar();
                });
            }
        }
        else if (e.PropertyName == nameof(AnimeItemViewModel.HasTags) ||
                 e.PropertyName == nameof(AnimeItemViewModel.HasNote) ||
                 e.PropertyName == nameof(AnimeItemViewModel.ShowEntryIndicators))
        {
            MainThread.BeginInvokeOnMainThread(() => OnIndicatorChanged(this, null, null));
        }
    }

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(AnimePosterCard), default(string));

    public static readonly BindableProperty TypeTagProperty =
        BindableProperty.Create(nameof(TypeTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: (b, _, n) =>
            {
                var card = (AnimePosterCard)b;
                card.HasTypeTag = !string.IsNullOrWhiteSpace(n as string);
                card.UpdateLeftChipsPosition();
            });

    /// <summary>
    /// Mean score, drawn as a second blue tag under the type tag. Tops and search results used
    /// to spell it out in the counter pill as "Score 8.72", which put a word where a number
    /// belongs and left the type tag alone at the top.
    /// </summary>
    public static readonly BindableProperty ScoreTagProperty =
        BindableProperty.Create(nameof(ScoreTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnScoreTagChanged);

    public static readonly BindableProperty PersonalScoreTagProperty =
        BindableProperty.Create(nameof(PersonalScoreTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnScoreTagChanged);

    public string PersonalScoreTag
    {
        get => (string)GetValue(PersonalScoreTagProperty);
        set => SetValue(PersonalScoreTagProperty, value);
    }

    public static readonly BindableProperty HasScoreTagProperty =
        BindableProperty.Create(nameof(HasScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasScoreTag
    {
        get => (bool)GetValue(HasScoreTagProperty);
        private set => SetValue(HasScoreTagProperty, value);
    }

    public static readonly BindableProperty HasPersonalScoreTagProperty =
        BindableProperty.Create(nameof(HasPersonalScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasPersonalScoreTag
    {
        get => (bool)GetValue(HasPersonalScoreTagProperty);
        private set => SetValue(HasPersonalScoreTagProperty, value);
    }

    public static readonly BindableProperty HasBothScoreTagsProperty =
        BindableProperty.Create(nameof(HasBothScoreTags), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBothScoreTags
    {
        get => (bool)GetValue(HasBothScoreTagsProperty);
        private set => SetValue(HasBothScoreTagsProperty, value);
    }

    public static readonly BindableProperty HasAnyScoreTagProperty =
        BindableProperty.Create(nameof(HasAnyScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasAnyScoreTag
    {
        get => (bool)GetValue(HasAnyScoreTagProperty);
        private set => SetValue(HasAnyScoreTagProperty, value);
    }
}

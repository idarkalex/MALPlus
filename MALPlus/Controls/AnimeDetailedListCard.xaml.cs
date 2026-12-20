using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using MALPlus.Converters;
using MALPlus.Models.Enums;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls;

namespace MALPlus.Controls;

public partial class AnimeDetailedListCard : ContentView
{
    private static readonly StringToImageSourceConverter PosterImageConverter = new();
    private string _appliedPosterUrl;
    private int _posterLoadSeq;
    private object _lastBindingContext;
    private bool _hadNonNullBindingContext;
    private AnimeItemViewModel _subscribedItemVm;

#if WINDOWS
    private Microsoft.UI.Xaml.UIElement _winElement;
#endif

    public static readonly BindableProperty PosterUrlProperty =
        BindableProperty.Create(nameof(PosterUrl), typeof(string), typeof(AnimeDetailedListCard), default(string),
            propertyChanged: OnPosterUrlChanged);

    public string PosterUrl
    {
        get => (string)GetValue(PosterUrlProperty);
        set => SetValue(PosterUrlProperty, value);
    }

    public static readonly BindableProperty IsStandaloneProperty =
        BindableProperty.Create(nameof(IsStandalone), typeof(bool), typeof(AnimeDetailedListCard), false);

    public bool IsStandalone
    {
        get => (bool)GetValue(IsStandaloneProperty);
        set => SetValue(IsStandaloneProperty, value);
    }

    public event EventHandler<object> LongPressed;

    public AnimeDetailedListCard()
    {
        InitializeComponent();
        V2PosterImage.HandlerChanged += OnPosterImageHandlerChanged;
        Loaded += OnCardLoaded;
        Unloaded += OnCardUnloaded;

        var longPress = new LongPressGestureRecognizer();
        longPress.LongPressed += OnLongPressed;
        GestureRecognizers.Add(longPress);

#if WINDOWS
        for (var i = GestureRecognizers.Count - 1; i >= 0; i--)
        {
            if (GestureRecognizers[i] is LongPressGestureRecognizer lp)
            {
                lp.LongPressed -= OnLongPressed;
                GestureRecognizers.RemoveAt(i);
            }
        }
#endif
    }

    private static void OnPosterUrlChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((AnimeDetailedListCard)bindable).UpdatePosterImage(newValue as string);
    }

    private bool _posterRequestedWithHandler;

    private void OnPosterImageHandlerChanged(object sender, EventArgs e)
    {
        if (V2PosterImage?.Handler?.PlatformView == null)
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
        _posterRequestedWithHandler = V2PosterImage?.Handler?.PlatformView != null;
        if (V2PosterImage == null)
            return;
        if (string.IsNullOrWhiteSpace(url))
        {
#if ANDROID
            if (V2PosterImage.Handler?.PlatformView is Android.Widget.ImageView clearIv)
                clearIv.SetImageDrawable(null);
#endif
            if (V2PosterImage.Source != null)
                V2PosterImage.Source = null;
            return;
        }

#if ANDROID
        if (MALPlus.Services.AndroidPosterThumbnailCache.Apply(
                V2PosterImage,
                url,
                () => _posterLoadSeq == seq && string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal)))
        {
            return;
        }
#endif
        if (V2PosterImage.Source != null)
            V2PosterImage.Source = null;
        V2PosterImage.Source = PosterImageConverter.Convert(url, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;
    }

    private void OnCardLoaded(object sender, EventArgs e)
    {
        MALPlus.XShared.Utils.Settings.ShowPosterProgressBarChanged -= OnShowProgressBarSettingChanged;
        MALPlus.XShared.Utils.Settings.ShowPosterProgressBarChanged += OnShowProgressBarSettingChanged;
        UpdateProgressBars();
    }

    private void OnCardUnloaded(object sender, EventArgs e)
    {
        MALPlus.XShared.Utils.Settings.ShowPosterProgressBarChanged -= OnShowProgressBarSettingChanged;
    }

    protected override void OnBindingContextChanged()
    {
        if (!IsStandalone && !ReferenceEquals(_lastBindingContext, BindingContext))
        {
            _lastBindingContext = BindingContext;
            _posterLoadSeq++;
            _appliedPosterUrl = null;
            _posterRequestedWithHandler = false;
            if (BindingContext == null && V2PosterImage != null)
            {
                if (V2PosterImage.Source != null)
                    V2PosterImage.Source = null;
#if ANDROID
                if (V2PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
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

        UpdateStepperButtons();

        if (IsStandalone)
            return;

        if (BindingContext != null)
        {
            _hadNonNullBindingContext = true;
            if (_appliedPosterUrl == null && !string.IsNullOrWhiteSpace(PosterUrl))
                UpdatePosterImage(PosterUrl, force: true);
            return;
        }

        if (_hadNonNullBindingContext)
        {
            _hadNonNullBindingContext = false;
            _posterLoadSeq++;
            _appliedPosterUrl = null;
            if (V2PosterImage != null)
            {
                if (V2PosterImage.Source != null)
                    V2PosterImage.Source = null;
#if ANDROID
                if (V2PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
                    iv.SetImageDrawable(null);
#endif
            }
        }
    }

    private void OnItemVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnimeItemViewModel.MyEpisodes) ||
            e.PropertyName == nameof(AnimeItemViewModel.AllEpisodesFocused) ||
            e.PropertyName == nameof(AnimeItemViewModel.IncrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.DecrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.MyStatus) ||
            e.PropertyName == nameof(AnimeItemViewModel.IsOnMyList))
        {
            if (MainThread.IsMainThread)
                UpdateStepperButtons();
            else
                MainThread.BeginInvokeOnMainThread(UpdateStepperButtons);
        }
    }

    private void UpdateStepperButtons()
    {
        if (V2StepperLayout == null)
            return;

        var itemVm = BindingContext as AnimeItemViewModel;
        bool onList = IsStandalone || (itemVm != null && itemVm.IsOnMyList);

        bool canPlus = itemVm == null ||
                       (itemVm.IncrementEpsVisibility &&
                        (itemVm.AllEpisodesFocused == 0 || itemVm.MyEpisodesFocused < itemVm.AllEpisodesFocused));
        bool canMinus = itemVm == null || itemVm.MyEpisodesFocused > 0;

        ApplyStepper(V2StepperLayout, V2PlusButton, V2MinusButton, onList, canPlus, canMinus);
        UpdateProgressBars();
    }

    // Both halves stay put (fixed stepper geometry); an unusable direction
    // reads as disabled instead of vanishing and reflowing the row.
    private static void ApplyStepper(View layout, View plus, View minus, bool onList, bool canPlus, bool canMinus)
    {
        if (layout == null)
            return;
        if (!onList)
        {
            if (layout.IsVisible)
                layout.IsVisible = false;
            return;
        }

        if (!layout.IsVisible)
            layout.IsVisible = true;
        if (plus != null)
        {
            if (!plus.IsVisible)
                plus.IsVisible = true;
            if (plus.IsEnabled != canPlus)
                plus.IsEnabled = canPlus;
            var plusOpacity = canPlus ? 1.0 : 0.35;
            if (Math.Abs(plus.Opacity - plusOpacity) > 0.01)
                plus.Opacity = plusOpacity;
        }
        if (minus != null)
        {
            if (!minus.IsVisible)
                minus.IsVisible = true;
            if (minus.IsEnabled != canMinus)
                minus.IsEnabled = canMinus;
            var minusOpacity = canMinus ? 1.0 : 0.35;
            if (Math.Abs(minus.Opacity - minusOpacity) > 0.01)
                minus.Opacity = minusOpacity;
        }
    }

    // Same rule as the grid poster's bar: only in-progress entries (partially
    // watched, Watching/OnHold/Dropped) and only when the setting is on.
    private void UpdateProgressBars()
    {
        double fraction = 0;
        if (MALPlus.XShared.Utils.Settings.ShowPosterProgressBar &&
            BindingContext is AnimeItemViewModel itemVm)
        {
            int total = itemVm.AllEpisodesFocused;
            int watched = itemVm.MyEpisodesFocused;
            bool inProgress = total > 0 && watched > 0 && watched < total &&
                              (itemVm.MyStatus == AnimeStatus.Watching ||
                               itemVm.MyStatus == AnimeStatus.OnHold ||
                               itemVm.MyStatus == AnimeStatus.Dropped);
            if (inProgress)
                fraction = Math.Min(1.0, (double)watched / total);
        }

        var bar = V2ProgressBar;
        if (bar == null)
            return;
        if (fraction <= 0d)
        {
            if (bar.IsVisible)
                bar.IsVisible = false;
            return;
        }
        if (Math.Abs(bar.ScaleX - fraction) > 0.001)
            bar.ScaleX = fraction;
        if (!bar.IsVisible)
            bar.IsVisible = true;
    }

    private void OnShowProgressBarSettingChanged()
        => MainThread.BeginInvokeOnMainThread(UpdateProgressBars);

    private void OnPlusTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm && vm.IncrementWatchedCommand.CanExecute(null))
            vm.IncrementWatchedCommand.Execute(null);
    }

    private void OnMinusTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm && vm.DecrementWatchedCommand.CanExecute(null))
            vm.DecrementWatchedCommand.Execute(null);
    }

    private async void OnStatusPickerTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm)
            await ShowStatusPickerAsync(vm);
    }

    internal static async System.Threading.Tasks.Task ShowStatusPickerAsync(AnimeItemViewModel vm)
    {
        if (vm == null)
            return;

        bool isAnime = vm.ParentAbstraction?.RepresentsAnime ?? true;
        var current = vm.MyStatus;
        var choices = new (AnimeStatus Status, string Label)[]
        {
            (AnimeStatus.Watching, isAnime ? "Watching" : "Reading"),
            (AnimeStatus.Completed, "Completed"),
            (AnimeStatus.OnHold, "On Hold"),
            (AnimeStatus.Dropped, "Dropped"),
            (AnimeStatus.PlanToWatch, isAnime ? "Plan to Watch" : "Plan to Read")
        };

        var rows = new List<OptionsSheetItem>(choices.Length);
        foreach (var (st, label) in choices)
            rows.Add(new OptionsSheetItem(label, null, value: st == current ? "✓" : null));

        var picked = await OptionsSheetHost.PickAsync(vm.Title, "Change status", rows);
        if (string.IsNullOrEmpty(picked))
            return;

        foreach (var (st, label) in choices)
        {
            if (label == picked && st != current)
            {
                vm.ChangeStatus(st);
                break;
            }
        }
    }

    private async void OnProgressBadgeTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm)
            await ShowProgressPromptAsync(vm);
    }

    internal static async System.Threading.Tasks.Task ShowProgressPromptAsync(AnimeItemViewModel vm)
    {
        if (vm == null)
            return;

        bool isAnime = vm.ParentAbstraction?.RepresentsAnime ?? true;
        bool byVolumes = !isAnime && Settings.MangaFocusVolumes;
        string label = byVolumes ? "Volumes read" : isAnime ? "Episodes watched" : "Chapters read";
        int current = vm.MyEpisodesFocused;
        int total = vm.AllEpisodesFocused;
        string hint = total > 0 ? $"0 - {total}" : "Enter number";

        var result = await OptionsSheetHost.PromptAsync(
            vm.Title,
            label,
            current.ToString(),
            hint,
            maxLength: 5,
            keyboard: Keyboard.Numeric);

        if (string.IsNullOrWhiteSpace(result))
            return;

        if (int.TryParse(result.Trim(), out int count) && count >= 0)
        {
            if (total > 0 && count > total)
                count = total;
            if (count != current)
            {
                vm.WatchedEpsInput = count.ToString();
                vm.ChangeWatchedEps();
            }
        }
    }

    private void NotifyLongPressed()
    {
        if (BindingContext == null)
            return;

        LongPressed?.Invoke(this, BindingContext);
        Element current = Parent;
        while (current != null)
        {
            if (current is AnimePosterGrid grid)
            {
                grid.RaiseItemLongPressed(BindingContext);
                break;
            }
            current = current.Parent;
        }
    }

    private void OnLongPressed(object sender, EventArgs e) => NotifyLongPressed();

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
#if WINDOWS
        if (_winElement != null)
        {
            _winElement.RightTapped -= OnWinRightTapped;
            _winElement = null;
        }
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
        {
            _winElement = element;
            _winElement.RightTapped += OnWinRightTapped;
        }
#endif
    }

#if WINDOWS
    private void OnWinRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (BindingContext == null)
            return;
        e.Handled = true;
        NotifyLongPressed();
    }
#endif
}

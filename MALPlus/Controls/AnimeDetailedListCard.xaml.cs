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

    private void UpdatePosterImage(string url)
    {
        if (string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal))
            return;

        _appliedPosterUrl = url;
        if (string.IsNullOrWhiteSpace(url))
        {
            PosterImage.Source = null;
            return;
        }

#if ANDROID
        if (PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
            iv.SetImageDrawable(null);
#else
        PosterImage.Source = null;
#endif
        PosterImage.Source = PosterImageConverter.Convert(url, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;
    }

    protected override void OnBindingContextChanged()
    {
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
            return;
        }

        if (_hadNonNullBindingContext)
        {
            _hadNonNullBindingContext = false;
            UpdatePosterImage(null);
        }
    }

    private void OnItemVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnimeItemViewModel.MyEpisodes) ||
            e.PropertyName == nameof(AnimeItemViewModel.IncrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.DecrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.MyStatus) ||
            e.PropertyName == nameof(AnimeItemViewModel.IsOnMyList))
        {
            MainThread.BeginInvokeOnMainThread(UpdateStepperButtons);
        }
    }

    private void UpdateStepperButtons()
    {
        if (StepperLayout == null)
            return;

        var itemVm = BindingContext as AnimeItemViewModel;
        bool onList = IsStandalone || (itemVm != null && itemVm.IsOnMyList);
        if (!onList)
        {
            StepperLayout.IsVisible = false;
            return;
        }

        bool canPlus = itemVm == null ||
                       (itemVm.IncrementEpsVisibility &&
                        (itemVm.AllEpisodesFocused == 0 || itemVm.MyEpisodesFocused < itemVm.AllEpisodesFocused));
        bool canMinus = itemVm == null || itemVm.MyEpisodesFocused > 0;

        PlusButton.IsVisible = canPlus;
        MinusButton.IsVisible = canMinus;
        MinusButton.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = canPlus ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(10, 0, 0, 12)
        };
        StepperLayout.IsVisible = canPlus || canMinus;
    }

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
        if (BindingContext is not AnimeItemViewModel vm)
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
        if (BindingContext is not AnimeItemViewModel vm)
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

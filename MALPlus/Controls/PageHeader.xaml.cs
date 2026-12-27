using System.Windows.Input;

namespace MALPlus.Controls;

public partial class PageHeader : ContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(PageHeader), string.Empty);

    public static readonly BindableProperty SubtitleProperty =
        BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(PageHeader), string.Empty,
            propertyChanged: OnSubtitleChanged);

    public static readonly BindableProperty ShowBackButtonProperty =
        BindableProperty.Create(nameof(ShowBackButton), typeof(bool), typeof(PageHeader), true);

    public static readonly BindableProperty ShowBottomBorderProperty =
        BindableProperty.Create(nameof(ShowBottomBorder), typeof(bool), typeof(PageHeader), false);

    public static readonly BindableProperty TrailingContentProperty =
        BindableProperty.Create(nameof(TrailingContent), typeof(View), typeof(PageHeader), null);

    public static readonly BindableProperty BackCommandProperty =
        BindableProperty.Create(nameof(BackCommand), typeof(ICommand), typeof(PageHeader), null);

    public static readonly BindableProperty HeaderBackgroundColorProperty =
        BindableProperty.Create(nameof(HeaderBackgroundColor), typeof(Color), typeof(PageHeader), Colors.Transparent);

    public event EventHandler BackClicked;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public bool ShowBackButton
    {
        get => (bool)GetValue(ShowBackButtonProperty);
        set => SetValue(ShowBackButtonProperty, value);
    }

    public bool ShowBottomBorder
    {
        get => (bool)GetValue(ShowBottomBorderProperty);
        set => SetValue(ShowBottomBorderProperty, value);
    }

    public View TrailingContent
    {
        get => (View)GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    public ICommand BackCommand
    {
        get => (ICommand)GetValue(BackCommandProperty);
        set => SetValue(BackCommandProperty, value);
    }

    public Color HeaderBackgroundColor
    {
        get => (Color)GetValue(HeaderBackgroundColorProperty);
        set => SetValue(HeaderBackgroundColorProperty, value);
    }

    public PageHeader()
    {
        InitializeComponent();
        SubtitleLabel.IsVisible = !string.IsNullOrWhiteSpace(Subtitle);
    }

    private static void OnSubtitleChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is PageHeader header && header.SubtitleLabel != null)
        {
            header.SubtitleLabel.IsVisible = !string.IsNullOrWhiteSpace(newValue as string);
        }
    }

    private async void OnBackButtonTapped(object sender, TappedEventArgs e)
    {
        if (BackClicked != null)
        {
            BackClicked.Invoke(this, EventArgs.Empty);
            return;
        }

        if (BackCommand != null && BackCommand.CanExecute(null))
        {
            BackCommand.Execute(null);
            return;
        }

        try
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("..");
                return;
            }
        }
        catch { }

        try
        {
            if (Navigation != null && Navigation.NavigationStack.Count > 1)
                await Navigation.PopAsync();
        }
        catch { }
    }
}

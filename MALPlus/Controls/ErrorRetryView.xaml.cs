using System.Windows.Input;

namespace MALPlus.Controls;

/// <summary>
/// Reusable theme-aware inline error state with a retry action.
/// </summary>
public partial class ErrorRetryView : ContentView
{
    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(ErrorRetryView), "Something went wrong.");

    public static readonly BindableProperty ButtonTextProperty =
        BindableProperty.Create(nameof(ButtonText), typeof(string), typeof(ErrorRetryView), "Retry");

    public static readonly BindableProperty RetryCommandProperty =
        BindableProperty.Create(nameof(RetryCommand), typeof(ICommand), typeof(ErrorRetryView), null);

    public event EventHandler RetryRequested;

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public string ButtonText
    {
        get => (string)GetValue(ButtonTextProperty);
        set => SetValue(ButtonTextProperty, value);
    }

    public ICommand RetryCommand
    {
        get => (ICommand)GetValue(RetryCommandProperty);
        set => SetValue(RetryCommandProperty, value);
    }

    public ErrorRetryView()
    {
        InitializeComponent();
    }

    private void OnRetryClicked(object sender, EventArgs e)
    {
        RetryRequested?.Invoke(this, EventArgs.Empty);
        if (RetryCommand?.CanExecute(null) == true)
            RetryCommand.Execute(null);
    }
}

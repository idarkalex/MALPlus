using System;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls;
using MALPlus.XShared.Utils;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class FloatingShareButton : ContentView
{
    private bool _isSubscribed;

    public FloatingShareButton()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, EventArgs e)
    {
        Subscribe();
    }

    private void OnUnloaded(object sender, EventArgs e)
    {
        Unsubscribe();
    }

    public void Subscribe()
    {
        if (_isSubscribed)
            return;

        try
        {
            var manager = ResourceLocator.ShareManager;
            if (manager != null)
            {
                manager.TimerStateChanged += OnTimerStateChanged;
                _isSubscribed = true;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("FloatingShareButton", "MALPLUS FloatingShareButton Subscribe failed: " + ex.Message);
        }
    }

    public void Unsubscribe()
    {
        if (!_isSubscribed)
            return;

        try
        {
            var manager = ResourceLocator.ShareManager;
            if (manager != null)
            {
                manager.TimerStateChanged -= OnTimerStateChanged;
            }
        }
        catch { }
        finally
        {
            _isSubscribed = false;
        }
    }

    private void OnTimerStateChanged(object sender, bool isRunning)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (isRunning)
            {
                await ShowAsync();
            }
            else
            {
                await HideAsync();
            }
        });
    }

    private async Task ShowAsync()
    {
        if (!MALPlus.XShared.Utils.Settings.EnableShareButton)
            return;

        IsVisible = true;
        TranslationY = 20;
        Opacity = 0;
        await Task.WhenAll(
            this.FadeToAsync(1, 250, Easing.CubicOut),
            this.TranslateToAsync(0, 0, 250, Easing.CubicOut)
        );
    }

    private async Task HideAsync()
    {
        if (!IsVisible)
            return;

        try
        {
            await Task.WhenAll(
                this.FadeToAsync(0, 200, Easing.CubicIn),
                this.TranslateToAsync(0, 20, 200, Easing.CubicIn)
            );
        }
        finally
        {
            IsVisible = false;
        }
    }

    private async void OnShareTapped(object sender, EventArgs e)
    {
        try
        {
            var model = ResourceLocator.ShareManager.GetCurrentShareCardModel();
            ResourceLocator.ShareManager.Dismiss();
            if (model != null)
            {
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            }
            else
            {
                var msg = ResourceLocator.ShareManager.GenerateMessage();
                if (!string.IsNullOrEmpty(msg))
                {
                    var provider = AppServices.Get<IShareProvider>();
                    provider?.Share(msg);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("FloatingShareButton", "MALPLUS FloatingShareButton OnShareTapped failed: " + ex.Message);
        }
    }

    private void OnDismissTapped(object sender, EventArgs e)
    {
        ResourceLocator.ShareManager.Dismiss();
    }
}

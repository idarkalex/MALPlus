using System;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Misc;
using MALPlus.Services;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.NavArgs;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MALPlus.Views;

public partial class InterestStackDetailPage : ContentPage
{
    private readonly InterestStackSummary _summary;
    private string _stackUrl;
    private bool _loaded;

    public InterestStackDetailPage(InterestStackSummary summary)
    {
        InitializeComponent();
        _summary = summary;
        _stackUrl = summary?.Url;

        Title = "Interest Stack";
        StackTitleLabel.Text = summary?.Title ?? string.Empty;
        StackMetaLabel.Text = summary?.MetaLine ?? string.Empty;
        if (summary != null && summary.HasDescription)
        {
            StackDescriptionLabel.Text = summary.Description;
            StackDescriptionLabel.IsVisible = true;
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded || _summary == null || _summary.MalId <= 0)
            return;
        _loaded = true;

        LoadingIndicator.IsVisible = true;
        LoadingIndicator.IsRunning = true;
        try
        {
            var detail = await InterestStacksQuery.GetStackDetailAsync(_summary.MalId);
            if (detail != null)
            {
                if (!string.IsNullOrWhiteSpace(detail.Url))
                    _stackUrl = detail.Url;
                StackTitleLabel.Text = detail.Title;
                StackMetaLabel.Text = detail.MetaLine;
                if (detail.HasDescription)
                {
                    StackDescriptionLabel.Text = detail.Description;
                    StackDescriptionLabel.IsVisible = true;
                }
                EntriesList.ItemsSource = detail.Entries;
                if (detail.Entries != null && detail.Entries.Count > 0)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        try
                        {
#if ANDROID
                            if (EntriesList.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                                rv.ScrollToPosition(0);
                            else
#endif
                                EntriesList.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
                        }
                        catch { }
                    });
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("InterestStacks", "MALPLUS load stack detail failed: " + ex.Message);
        }
        finally
        {
            LoadingIndicator.IsRunning = false;
            LoadingIndicator.IsVisible = false;
        }
    }

    private async void OnEntryTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (e.Parameter is not InterestStackEntry entry || entry.MalId <= 0)
                return;

            var args = new AnimeDetailsPageNavigationArgs(entry.MalId, entry.DisplayTitle, null, null, null)
            {
                AnimeMode = entry.IsAnime,
                Source = PageIndex.PageAnimeDetails
            };
            MauiDetailsNavigationHandoff.Set(args);
            var title = Uri.EscapeDataString(entry.DisplayTitle ?? string.Empty);
            var route = entry.IsAnime
                ? $"animedetails?id={entry.MalId}&title={title}"
                : $"animedetails?id={entry.MalId}&title={title}&manga=true";
            await Shell.Current.GoToAsync(route);
        }
        catch (Exception ex)
        {
            AppLog.Warn("InterestStacks", "MALPLUS open stack entry failed: " + ex.Message);
        }
    }

    private async void OnBackClicked(object sender, EventArgs e)
    {
        try { await Navigation.PopAsync(); } catch { }
    }

    private async void OnOpenInBrowserTapped(object sender, TappedEventArgs e)
        => await OpenInBrowserAsync();

    private async void OnOpenInBrowserClicked(object sender, EventArgs e)
        => await OpenInBrowserAsync();

    private async System.Threading.Tasks.Task OpenInBrowserAsync()
    {
        if (string.IsNullOrWhiteSpace(_stackUrl))
            return;
        try
        {
            await Launcher.OpenAsync(new Uri(_stackUrl));
        }
        catch (Exception ex)
        {
            AppLog.Warn("InterestStacks", "MALPLUS open stack URL failed: " + ex.Message);
        }
    }
}

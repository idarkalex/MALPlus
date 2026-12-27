using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using MALPlus.Models.Models.Misc;
using MALPlus.Services;
using MALPlus.XShared.Comm.Discovery;
using Microsoft.Maui.Controls;

namespace MALPlus.Views;

public partial class InterestStacksPage : ContentPage
{
    private readonly int _malId;
    private readonly bool _isAnime;
    private readonly string _mediaTitle;
    private readonly ObservableCollection<InterestStackSummary> _items = new();

    private bool _notesOnly;
    private int _page = 1;
    private bool _hasNextPage = true;
    private bool _isLoading;
    private bool _initialized;

    public InterestStacksPage(int malId = 0, bool isAnime = true, string mediaTitle = null)
    {
        InitializeComponent();
        _malId = malId;
        _isAnime = isAnime;
        _mediaTitle = mediaTitle;

        Title = "Interest Stacks";
        StacksHeader.Subtitle = malId > 0 && !string.IsNullOrWhiteSpace(mediaTitle)
            ? $"User-curated collections featuring {mediaTitle}"
            : "User-curated themed collections from MyAnimeList";

        StacksList.ItemsSource = _items;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_initialized)
        {
            _initialized = true;
            await ReloadAsync();
        }
    }

    private void UpdateFilterChips()
    {
        if (Application.Current?.Resources == null) return;
        var active = Application.Current.Resources.TryGetValue("TabChipActiveButtonStyle", out var a) ? a as Style : null;
        var inactive = Application.Current.Resources.TryGetValue("TabChipButtonStyle", out var i) ? i as Style : null;
        if (active == null || inactive == null) return;

        AllFilterButton.Style = _notesOnly ? inactive : active;
        NotesFilterButton.Style = _notesOnly ? active : inactive;
    }

    private async void OnAllFilterClicked(object sender, EventArgs e)
    {
        if (!_notesOnly) return;
        _notesOnly = false;
        UpdateFilterChips();
        await ReloadAsync();
    }

    private async void OnNotesFilterClicked(object sender, EventArgs e)
    {
        if (_notesOnly) return;
        _notesOnly = true;
        UpdateFilterChips();
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _page = 1;
        _hasNextPage = true;
        _items.Clear();
        EmptyState.IsVisible = false;
        LoadingIndicator.IsVisible = true;
        LoadingIndicator.IsRunning = true;

        await LoadPageAsync(isInitial: true);

        LoadingIndicator.IsRunning = false;
        LoadingIndicator.IsVisible = false;
        EmptyState.IsVisible = _items.Count == 0;

        if (_items.Count > 0)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
#if ANDROID
                    if (StacksList.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                        rv.ScrollToPosition(0);
                    else
#endif
                        StacksList.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
                }
                catch { }
            });
        }
    }

    private async Task LoadPageAsync(bool isInitial)
    {
        if (_isLoading || !_hasNextPage)
            return;

        _isLoading = true;
        if (!isInitial)
        {
            LoadMoreIndicator.IsVisible = true;
            LoadMoreIndicator.IsRunning = true;
        }

        try
        {
            bool? hasNotes = _notesOnly ? true : null;
            var (items, hasNext) = _malId > 0
                ? await InterestStacksQuery.GetMediaStacksAsync(_malId, _isAnime, hasNotes: hasNotes, page: _page, limit: 20)
                : await InterestStacksQuery.GetStacksAsync(stackType: _isAnime ? "anime" : "manga", hasNotes: hasNotes, page: _page, limit: 20);

            if (isInitial)
            {
                _items.Clear();
                foreach (var item in items)
                    _items.Add(item);
                // Re-bind ItemsSource cleanly on Android so RecyclerView resets scroll offset to top.
                StacksList.ItemsSource = null;
                StacksList.ItemsSource = _items;
            }
            else
            {
                foreach (var item in items)
                    _items.Add(item);
            }

            _hasNextPage = hasNext && items.Count > 0;
            _page++;
        }
        catch (Exception ex)
        {
            AppLog.Warn("InterestStacks", "MALPLUS load stacks failed: " + ex.Message);
            _hasNextPage = false;
            if (isInitial)
                EmptyStateLabel.Text = "Could not load interest stacks right now.";
        }
        finally
        {
            _isLoading = false;
            LoadMoreIndicator.IsRunning = false;
            LoadMoreIndicator.IsVisible = false;
        }
    }

    private async void OnRemainingItemsThresholdReached(object sender, EventArgs e)
    {
        if (!_isLoading && _hasNextPage && _items.Count > 0)
            await LoadPageAsync(isInitial: false);
    }

    private async void OnBackClicked(object sender, EventArgs e)
    {
        try { await Navigation.PopAsync(); } catch { }
    }

    private async void OnStackTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is InterestStackSummary stack && stack.MalId > 0)
            await Navigation.PushAsync(new InterestStackDetailPage(stack));
    }
}

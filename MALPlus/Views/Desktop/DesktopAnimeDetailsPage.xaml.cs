using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Services;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MALPlus.Views.Desktop;

/// <summary>
///     Windows Desktop Anime / Manga details page (Option B3): persistent sidebar + panoramic blurred
///     hero banner + 8 horizontal section tabs + 2-column Overview and virtualized detail tabs.
/// </summary>
[QueryProperty(nameof(MalId), "id")]
[QueryProperty(nameof(AnimeTitle), "title")]
[QueryProperty(nameof(InitialIsManga), "manga")]
[QueryProperty(nameof(InitialTabIndex), "tab")]
[QueryProperty(nameof(RandomMode), "random")]
public partial class DesktopAnimeDetailsPage : ContentPage, INotifyPropertyChanged, ITabSwipeHost
{
    private string _malId;
    public string MalId
    {
        get => _malId;
        set
        {
            _malId = value;
            EnsureInitialized();
        }
    }

    public string AnimeTitle { get; set; }
    public string InitialIsManga { get; set; }
    public int InitialTabIndex { get; set; }
    public string RandomMode { get; set; }

    private bool IsRandomMode => string.Equals(RandomMode, "true", StringComparison.OrdinalIgnoreCase);

    private AnimeDetailsPageViewModel Vm => BindingContext as AnimeDetailsPageViewModel;

    private AnimeDetailsPageViewModel _subscribedVm;
    private bool _isAppearing;
    private bool _initialized;
    private int _initializedId;
    private bool _initializedAnimeMode;
    private int _lastTabIndex = -1;
    private int _entryVersion;
    private string _generalError = string.Empty;
    private bool _hideFiller;
    private bool? _episodeSortDescending;
    private bool _randomBusy;
    private WebView _videoWebView;
    private ThemeRequest _currentThemeRequest;
    private bool _themeFallbackAttempted;
    private string _currentVideoUrl;
    private readonly VideoRetryPolicy _videoRetry = new();
    private CancellationTokenSource _fallbackNoticeCts;

    private bool _episodesLoaded;
    private bool _reviewsLoaded;
    private bool _recommendationsLoaded;
    private bool _relatedLoaded;
    private bool _charactersLoaded;
    private readonly HashSet<(int Tab, int Version)> _loadingTabs = new();

    public ObservableCollection<AnimeEpisode> DisplayedEpisodes { get; } = new();
    public ObservableCollection<AnimeDetailsPage.AnimeCharacterCard> DisplayedCharacters { get; } = new();
    public ObservableCollection<AnimeDetailsPage.MangaCharacterCard> DisplayedMangaCharacters { get; } = new();
    public ObservableCollection<AnimeDetailsPage.StaffCard> DisplayedStaff { get; } = new();

    public string GeneralErrorText => string.IsNullOrWhiteSpace(_generalError) ? "Unable to load general details." : _generalError;
    public bool GeneralErrorVisible => !string.IsNullOrWhiteSpace(_generalError);
    public bool GeneralContentVisible => Vm != null && !Vm.LoadingGlobal && !GeneralErrorVisible;
    public bool GeneralSynopsisEmptyVisible => GeneralContentVisible && string.IsNullOrWhiteSpace(Vm?.Synopsis);
    public bool DetailsContentVisible => Vm != null && !Vm.LoadingDetails && Vm.DetailsRows.Count > 0;

    public bool HasFillerEpisodes => Vm?.Episodes?.Any(e => e.Filler) == true;
    public string FilterFillerButtonText => _hideFiller ? "Show filler" : "Hide filler";
    public string EpisodeSortButtonText => (_episodeSortDescending ?? IsNaturalDescending()) ? "⇅ Newest" : "⇅ Oldest";
    public bool EpisodesEmptyVisible => Vm != null && !Vm.LoadingEpisodes && (Vm.Episodes?.Count ?? 0) == 0;
    public string EpisodesSummary => DisplayedEpisodes.Count > 0 ? $"{DisplayedEpisodes.Count} episodes" : string.Empty;

    public bool ReviewsEmptyVisible => Vm != null && !Vm.LoadingReviews && (Vm.Reviews?.Count ?? 0) == 0;
    public bool RecommendationsEmptyVisible => Vm != null && !Vm.LoadingRecommendations && (Vm.Recommendations?.Count ?? 0) == 0;
    public bool RelatedEmptyVisible => Vm != null && !Vm.LoadingRelated && (Vm.RelatedAnime?.Count ?? 0) == 0;
    public bool CharactersEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility &&
        (Vm.AnimeMode ? DisplayedCharacters.Count == 0 : DisplayedMangaCharacters.Count == 0);
    public bool StaffEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility && DisplayedStaff.Count == 0;

    private ICommand _opEdRowCommand;
    public ICommand OpEdRowCommand => _opEdRowCommand ??= new Command<string>(async text => await ResolveOpEdAsync(text));

    public DesktopAnimeDetailsPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.AnimeDetails;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isAppearing = true;
        VideoWebViewHelper.PlaybackError += OnVideoPlaybackError;
        VideoWebViewHelper.PlaybackStarted += OnVideoPlaybackStarted;
        AttachSubscriptions();
        EnsureInitialized();
        ShareFab?.Subscribe();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _isAppearing = false;
        VideoWebViewHelper.PlaybackError -= OnVideoPlaybackError;
        VideoWebViewHelper.PlaybackStarted -= OnVideoPlaybackStarted;
        HideVideoOverlay();
        DetailsSheet?.Dismiss();
        ShareFab?.Unsubscribe();
        DetachSubscriptions();
    }

    private void AttachSubscriptions()
    {
        DetachSubscriptions();
        if (BindingContext is AnimeDetailsPageViewModel vm)
        {
            _subscribedVm = vm;
            vm.ShowMoreRequested += OnShowMoreRequested;
            vm.PropertyChanged += OnVmPropertyChanged;
            vm.Episodes.CollectionChanged += OnEpisodesChanged;
            vm.Reviews.CollectionChanged += OnAnyCollectionChanged;
            vm.Recommendations.CollectionChanged += OnAnyCollectionChanged;
            vm.RelatedAnime.CollectionChanged += OnAnyCollectionChanged;
            vm.OPs.CollectionChanged += OnAnyCollectionChanged;
            vm.EDs.CollectionChanged += OnAnyCollectionChanged;
            vm.RequestVideoPlayback += ShowVideoOverlay;
        }
    }

    private void DetachSubscriptions()
    {
        if (_subscribedVm == null)
            return;
        _subscribedVm.ShowMoreRequested -= OnShowMoreRequested;
        _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
        _subscribedVm.Episodes.CollectionChanged -= OnEpisodesChanged;
        _subscribedVm.Reviews.CollectionChanged -= OnAnyCollectionChanged;
        _subscribedVm.Recommendations.CollectionChanged -= OnAnyCollectionChanged;
        _subscribedVm.RelatedAnime.CollectionChanged -= OnAnyCollectionChanged;
        _subscribedVm.OPs.CollectionChanged -= OnAnyCollectionChanged;
        _subscribedVm.EDs.CollectionChanged -= OnAnyCollectionChanged;
        _subscribedVm.RequestVideoPlayback -= ShowVideoOverlay;
        _subscribedVm = null;
    }

    private void EnsureInitialized()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(EnsureInitialized);
            return;
        }

        if (!_isAppearing)
            return;

        if (RandomFloatingControls != null)
            RandomFloatingControls.IsVisible = IsRandomMode;

        if (!int.TryParse(MalId, out var id) || id <= 0)
            return;

        var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
        var handoff = MauiDetailsNavigationHandoff.Take(id, !isManga);
        var args = handoff ?? new AnimeDetailsPageNavigationArgs(id, AnimeTitle, null, null, null)
        {
            SourceTabIndex = Math.Clamp(InitialTabIndex, 0, 7)
        };
        if (isManga)
            args.AnimeMode = false;
        if (handoff != null)
            args.AnimeMode = handoff.AnimeMode;

        if (handoff == null && _initialized && _initializedId == id && _initializedAnimeMode == args.AnimeMode && _lastTabIndex >= 0)
            args.SourceTabIndex = Math.Clamp(_lastTabIndex, 0, 7);

        var entryChanged = !_initialized || _initializedId != args.Id || _initializedAnimeMode != args.AnimeMode ||
                           Vm?.Id != args.Id || Vm?.AnimeMode != args.AnimeMode;
        if (!entryChanged)
            return;

        _initialized = true;
        _initializedId = args.Id;
        _initializedAnimeMode = args.AnimeMode;
        _entryVersion++;
        _episodesLoaded = _reviewsLoaded = _recommendationsLoaded = _relatedLoaded = _charactersLoaded = false;
        _selectedRange = null;
        EpisodeRanges.Clear();
        _loadingTabs.Clear();

#if WINDOWS
        if ((Shell.Current as AppShell)?.DesktopSidebar is Controls.Desktop.DesktopSidebar sidebar)
            sidebar.SetContextOverride(args.AnimeMode ? "anime_list" : "manga_list", parentHighlight: true);
#endif

        ApplyTabStripVisibility();
        Dispatcher.Dispatch(async () =>
        {
            if (Vm != null)
                await InitAsyncSafe(Vm, args);
        });
    }

    private async Task InitAsyncSafe(AnimeDetailsPageViewModel vm, AnimeDetailsPageNavigationArgs args)
    {
        try
        {
            _generalError = string.Empty;
            NotifyStateProperties();
            await vm.InitAsync(args, fakeDelay: false);
            while (vm.LoadingGlobal)
                await Task.Delay(80);

            var initialTab = Math.Clamp(args.SourceTabIndex, 0, 7);
            vm.DetailsPivotSelectedIndex = IsTabVisible(initialTab) ? initialTab : 0;
            _lastTabIndex = vm.DetailsPivotSelectedIndex;

            ApplyTabStripVisibility();
            ApplyTabActiveState();
            RefreshDisplayedEpisodes();
            ApplyCharacterStaffBindings();
            NotifyStateProperties();

            if (vm.DetailsPivotSelectedIndex > 0)
                _ = EnsureTabLoadedAsync(vm.DetailsPivotSelectedIndex);
        }
        catch (Exception ex)
        {
            _generalError = "Unable to load this title.";
            NotifyStateProperties();
            Console.WriteLine("MALPLUS DesktopDetails Init failed: " + ex.Message);
        }
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.AnimeStaffData) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.MangaCharacterData))
        {
            ApplyCharacterStaffBindings();
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.DetailsPivotSelectedIndex))
            ApplyTabActiveState();
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.OpEdVisible) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.Type) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.StaffTabTitle) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.AnimeMode))
            ApplyTabStripVisibility();

        NotifyStateProperties();
    }

    private void OnEpisodesChanged(object sender, NotifyCollectionChangedEventArgs e)
        => MainThread.BeginInvokeOnMainThread(() =>
        {
            RefreshDisplayedEpisodes();
            NotifyStateProperties();
        });

    private void OnAnyCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        => MainThread.BeginInvokeOnMainThread(NotifyStateProperties);

    private bool IsNaturalDescending()
        => string.Equals(Vm?.Status, "Currently Airing", StringComparison.OrdinalIgnoreCase);

    private const int EpisodeRangeSize = 100;
    public ObservableCollection<AnimeDetailsPage.EpisodeRangeItem> EpisodeRanges { get; } = new();
    private AnimeDetailsPage.EpisodeRangeItem _selectedRange;

    public bool HasEpisodeRanges => EpisodeRanges.Count > 1;

    public double RelatedCardHeight =>
        213d + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(142d) : 0d);

    private void OnEpisodeRangeTapped(object sender, TappedEventArgs e)
    {
        var range = e.Parameter as AnimeDetailsPage.EpisodeRangeItem
                    ?? (sender as VisualElement)?.BindingContext as AnimeDetailsPage.EpisodeRangeItem;
        if (range != null)
            SelectRange(range);
    }

    private void SelectRange(AnimeDetailsPage.EpisodeRangeItem range)
    {
        if (range == null)
            return;
        if (_selectedRange != null && _selectedRange != range)
            _selectedRange.IsSelected = false;
        _selectedRange = range;
        _selectedRange.IsSelected = true;
        PopulateRangeEpisodes(range);
    }

    private void PopulateRangeEpisodes(AnimeDetailsPage.EpisodeRangeItem range)
    {
        DisplayedEpisodes.Clear();
        var episodes = Vm?.Episodes;
        if (episodes == null || range == null)
            return;

        var filtered = episodes.Where(e =>
            e != null &&
            e.EpisodeId >= range.StartEpisode &&
            e.EpisodeId <= range.EndEpisode &&
            (!_hideFiller || !e.Filler));
        var desc = _episodeSortDescending ?? IsNaturalDescending();
        var ordered = desc ? filtered.OrderByDescending(e => e.EpisodeId) : filtered.OrderBy(e => e.EpisodeId);
        foreach (var ep in ordered)
            DisplayedEpisodes.Add(ep);

        if (ShowEpisodeScoreChart)
            UpdateEpisodeScoreChart();
    }

    private void RefreshDisplayedEpisodes()
    {
        DisplayedEpisodes.Clear();
        var episodes = Vm?.Episodes;
        if (episodes == null)
        {
            EpisodeRanges.Clear();
            _selectedRange = null;
            OnPropertyChanged(nameof(HasEpisodeRanges));
            UpdateEpisodeScoreChart();
            return;
        }

        var maxId = episodes.Count > 0 ? (int)episodes.Max(e => e?.EpisodeId ?? 0) : 0;
        if (maxId <= EpisodeRangeSize)
        {
            EpisodeRanges.Clear();
            _selectedRange = null;
            OnPropertyChanged(nameof(HasEpisodeRanges));

            var filtered = _hideFiller ? episodes.Where(e => !e.Filler) : episodes;
            var desc = _episodeSortDescending ?? IsNaturalDescending();
            var ordered = desc ? filtered.OrderByDescending(e => e.EpisodeId) : filtered.OrderBy(e => e.EpisodeId);
            foreach (var ep in ordered)
                DisplayedEpisodes.Add(ep);

            if (ShowEpisodeScoreChart)
                UpdateEpisodeScoreChart();
            return;
        }

        var episodeIdSet = new HashSet<long>(episodes.Where(e => e != null).Select(e => e.EpisodeId));
        var newRanges = new List<AnimeDetailsPage.EpisodeRangeItem>();
        for (var start = 1; start <= maxId; start += EpisodeRangeSize)
        {
            var end = Math.Min(start + EpisodeRangeSize - 1, maxId);
            var hasAny = false;
            for (var checkId = start; checkId <= end; checkId++)
            {
                if (episodeIdSet.Contains(checkId))
                {
                    hasAny = true;
                    break;
                }
            }
            if (hasAny)
                newRanges.Add(new AnimeDetailsPage.EpisodeRangeItem { StartEpisode = start, EndEpisode = end });
        }

        var rangesChanged = newRanges.Count != EpisodeRanges.Count ||
            newRanges.Where((r, i) => r.StartEpisode != EpisodeRanges[i].StartEpisode || r.EndEpisode != EpisodeRanges[i].EndEpisode).Any();
        if (rangesChanged)
        {
            EpisodeRanges.Clear();
            foreach (var r in newRanges)
                EpisodeRanges.Add(r);
        }

        AnimeDetailsPage.EpisodeRangeItem target = null;
        if (_selectedRange != null)
            target = EpisodeRanges.FirstOrDefault(r => r.StartEpisode == _selectedRange.StartEpisode);
        if (target == null)
        {
            var myWatched = Vm?.MyEpisodes ?? 0;
            if (myWatched > 0 && myWatched <= maxId)
                target = EpisodeRanges.FirstOrDefault(r => myWatched >= r.StartEpisode && myWatched <= r.EndEpisode);
            target ??= IsNaturalDescending() ? EpisodeRanges.LastOrDefault() : EpisodeRanges.FirstOrDefault();
        }

        OnPropertyChanged(nameof(HasEpisodeRanges));
        if (target != null)
            SelectRange(target);
    }

    private void ApplyCharacterStaffBindings()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(ApplyCharacterStaffBindings);
            return;
        }
        if (Vm == null)
            return;

        DisplayedCharacters.Clear();
        DisplayedMangaCharacters.Clear();
        DisplayedStaff.Clear();

        if (Vm.AnimeMode)
        {
            var pairs = Vm.AnimeStaffData?.AnimeCharacterPairs;
            if (pairs != null)
            {
                foreach (var pair in pairs)
                    DisplayedCharacters.Add(new AnimeDetailsPage.AnimeCharacterCard(pair));
            }
        }
        else if (Vm.MangaCharacterData != null)
        {
            foreach (var ch in Vm.MangaCharacterData)
                DisplayedMangaCharacters.Add(new AnimeDetailsPage.MangaCharacterCard(ch));
        }

        var staff = Vm.AnimeStaffData?.AnimeStaff;
        if (staff != null)
        {
            foreach (var person in staff)
                DisplayedStaff.Add(new AnimeDetailsPage.StaffCard(person));
        }

        NotifyStateProperties();
    }

    private bool IsTabVisible(int index)
    {
        if (Vm == null)
            return true;
        if (!Vm.AnimeMode)
            return index is not (1 or 2);
        if (index == 2)
            return Vm.OpEdVisible;
        if (Vm.Type?.Equals("Movie", StringComparison.OrdinalIgnoreCase) == true)
            return index != 1;
        return true;
    }

    private void ApplyTabStripVisibility()
    {
        var buttons = new[] { TabGeneral, TabEpisodes, TabOpEd, TabReviews, TabRecs, TabRelated, TabCharacters, TabStaff };
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null)
                buttons[i].IsVisible = IsTabVisible(i);
        }
        if (TabStaff != null && Vm != null)
            TabStaff.Text = Vm.StaffTabTitle;
    }

    private void ApplyTabActiveState()
    {
        var selected = Vm?.DetailsPivotSelectedIndex ?? 0;
        var buttons = new[] { TabGeneral, TabEpisodes, TabOpEd, TabReviews, TabRecs, TabRelated, TabCharacters, TabStaff };
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null)
                TabChipHelper.ApplyStyle(buttons[i], i == selected);
        }
    }

    private void OnTabButtonClicked(object sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string p && int.TryParse(p, out var tabIndex) && Vm != null)
        {
            Vm.DetailsPivotSelectedIndex = tabIndex;
            _lastTabIndex = tabIndex;
            try { Settings.DetailsLastTab = tabIndex; } catch { }
            ApplyTabActiveState();
            _ = EnsureTabLoadedAsync(tabIndex);
        }
    }

    private async Task EnsureTabLoadedAsync(int tabIndex)
    {
        if (Vm == null)
            return;

        var version = _entryVersion;
        if (!_loadingTabs.Add((tabIndex, version)))
            return;

        try
        {
            switch (tabIndex)
            {
                case 1 when !_episodesLoaded:
                    _episodesLoaded = true;
                    await Vm.LoadEpisodes();
                    break;
                case 3 when !_reviewsLoaded:
                    _reviewsLoaded = true;
                    await Vm.LoadReviews();
                    break;
                case 4 when !_recommendationsLoaded:
                    _recommendationsLoaded = true;
                    await Vm.LoadRecommendations();
                    break;
                case 5 when !_relatedLoaded:
                    _relatedLoaded = true;
                    await Vm.LoadRelatedAnime();
                    break;
                case 6 when !_charactersLoaded:
                    _charactersLoaded = true;
                    await Vm.LoadCharacters();
                    break;
                case 7:
                    if (!Vm.AnimeMode)
                    {
                        await Vm.LoadMangaAuthorsAsync(false);
                    }
                    else if (!_charactersLoaded)
                    {
                        _charactersLoaded = true;
                        await Vm.LoadCharacters();
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"MALPLUS DesktopDetails tab {tabIndex} load failed: {ex.Message}");
        }
        finally
        {
            _loadingTabs.Remove((tabIndex, version));
            NotifyStateProperties();
        }
    }

    private async void OnDesktopBackTapped(object sender, EventArgs e)
    {
        try
        {
            if (Navigation?.NavigationStack?.Count > 1)
                await Navigation.PopAsync();
            else
                await Shell.Current.GoToAsync("..");
        }
        catch { }
    }

    private async void OnStatusClicked(object sender, EventArgs e)
    {
        if (Vm == null)
            return;
        try
        {
            var options = new[]
            {
                AnimeStatus.Watching, AnimeStatus.Completed, AnimeStatus.OnHold,
                AnimeStatus.Dropped, AnimeStatus.PlanToWatch
            };
            var rows = options.Select(status => new OptionsSheetItem(
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false),
                "icon_status")).ToList();

            if (!Vm.AddAnimeVisibility)
                rows.Add(new OptionsSheetItem("Remove from list", "icon_list",
                    action: () => Vm.RemoveAnimeCommand?.Execute(null),
                    destructive: true));

            var choice = await OptionsSheetHost.PickAsync("Set status", null, rows);
            if (string.IsNullOrEmpty(choice))
                return;

            var index = Array.IndexOf(options.Select(status =>
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false)).ToArray(), choice);
            if (index < 0)
                return;

            if (Vm.AddAnimeVisibility && !await Vm.AddToListAsync())
                return;

            if (options[index] == AnimeStatus.Completed && Vm.IsRewatching)
            {
                await Vm.CompleteRewatchAsync();
                return;
            }
            Vm.ChangeStatus(options[index]);
        }
        catch { }
    }

    private async void OnScoreClicked(object sender, EventArgs e)
    {
        if (Vm == null)
            return;
        try
        {
            var rows = Enumerable.Range(0, 11)
                .Select(score => new OptionsSheetItem(score == 0 ? "0 (clear)" : score.ToString(), "icon_score"))
                .Reverse()
                .ToArray();
            var choice = await OptionsSheetHost.PickAsync("Set score", null, rows);
            if (string.IsNullOrEmpty(choice))
                return;
            if (int.TryParse(choice.Split(' ')[0], out var score))
                Vm.ChangeScoreCommand.Execute(score.ToString());
        }
        catch { }
    }

    private async void OnEpisodesCounterTapped(object sender, TappedEventArgs e)
    {
        var vm = Vm;
        if (vm == null)
            return;
        try
        {
            int.TryParse(vm.MyEpisodesBind?.Split('/')[0], out var current);
            int.TryParse(vm.MyEpisodesBind?.Split('/').LastOrDefault(), out var max);
            var entered = await OptionsSheetHost.PromptAsync(
                vm.AnimeMode ? "Episodes watched" : "Chapters read",
                max > 0 ? $"Max {max}" : string.Empty,
                current.ToString(),
                max > 0 ? $"Max {max}" : string.Empty,
                maxLength: 6);
            if (entered == null)
                return;
            vm.WatchedEpsInput = int.TryParse(entered.Trim(), out var watched) ? watched.ToString() : "0";
            vm.ChangeWatchedCommand.Execute(null);
        }
        catch { }
    }

    private void OnTrailerClicked(object sender, EventArgs e)
    {
        if (!string.IsNullOrEmpty(Vm?.TrailerUrl))
            ShowVideoOverlay(Vm.TrailerUrl);
    }

    private void OnShowMoreRequested()
    {
        var vm = Vm;
        if (vm == null || DetailsSheet == null)
            return;

        var onList = !vm.AddAnimeVisibility;
        var rows = new List<OptionsSheetItem>
        {
            new("Forum board", "icon_forum", action: async () =>
            {
                var title = Uri.EscapeDataString(vm.Title ?? string.Empty);
                var manga = vm.AnimeMode ? "0" : "1";
                await Shell.Current.GoToAsync($"forumboard?anime={vm.Id}&title={title}&manga={manga}");
            })
        };

        if (onList)
        {
            rows.Add(new OptionsSheetItem("Note", "icon_note", action: () =>
                DetailsSheet.OpenPrompt("Note", null, vm.Comment, "Write a note...", 2000, false,
                    val => _ = vm.ChangeCommentAsync(val), null, multiline: true)));
            rows.Add(new OptionsSheetItem("Tags", "icon_tag", action: () =>
                DetailsSheet.OpenPrompt("Tags", "Separate them with commas", vm.TagsText, "favorite, rewatching...", 200, false,
                    val => _ = vm.ChangeTagsAsync(val), null, keyboard: Keyboard.Text)));
        }

        rows.Add(new OptionsSheetItem("Open in browser", "icon_search", vm.OpenInMalCommand));
        if (onList)
            rows.Add(new OptionsSheetItem("Remove from my list", "icon_list", vm.RemoveAnimeCommand, destructive: true));

        DetailsSheet.Open("More", vm.Title, rows);
    }

    private void OnShareButtonTapped(object sender, TappedEventArgs e)
    {
        var vm = Vm;
        if (vm == null || DetailsSheet == null)
            return;

        var onList = !vm.AddAnimeVisibility;
        var rows = new List<OptionsSheetItem>
        {
            new("Recommend to friends", "icon_share", action: async () =>
            {
                var msg = ResourceLocator.ShareManager.GenerateRecommendMessage(
                    vm.Title, vm.Id, vm.AnimeMode, vm.GlobalScore, vm.Type, vm.AllEpisodes);
                var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
                DetailsSheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(new ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = vm.AnimeMode,
                    ImageUrl = vm.DetailImage,
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = !string.IsNullOrWhiteSpace(vm.GeneralSeason) ? vm.GeneralSeason : vm.StartYear,
                    TotalEpisodes = vm.AllEpisodes,
                    StatusText = "Recommended",
                    ShareText = msg,
                    Url = url
                });
            })
        };

        if (onList)
        {
            rows.Add(new OptionsSheetItem("Share my progress", "icon_user", action: async () =>
            {
                var isVolumes = !vm.AnimeMode && XShared.Utils.Settings.MangaFocusVolumes;
                var watched = isVolumes ? vm.MyVolumes : vm.MyEpisodes;
                var total = isVolumes ? vm.AllVolumes : vm.AllEpisodes;
                var statusText = vm.IsRewatching
                    ? (vm.AnimeMode ? "Rewatching" : "Rereading")
                    : vm.MyStatus.ToString();
                var msg = ResourceLocator.ShareManager.GenerateMyEntryMessage(
                    vm.Title, vm.Id, vm.AnimeMode, statusText, (int)vm.MyScore, watched, total);
                var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
                DetailsSheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(new ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = vm.AnimeMode,
                    IsVolumes = isVolumes,
                    ImageUrl = vm.DetailImage,
                    Score = (int)vm.MyScore,
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = !string.IsNullOrWhiteSpace(vm.GeneralSeason) ? vm.GeneralSeason : vm.StartYear,
                    WatchedEpisodes = watched,
                    TotalEpisodes = total,
                    RewatchCount = vm.RewatchCount,
                    StatusText = statusText,
                    ProgressText = total > 0 ? $"{watched}/{total}" : $"{watched} {(vm.AnimeMode ? "eps" : (isVolumes ? "vol" : "ch"))}",
                    ShareText = msg,
                    Url = url
                });
            }));
        }

        rows.Add(new OptionsSheetItem("Copy link to clipboard", "icon_copy", vm.CopyToClipboardCommand));
        rows.Add(new OptionsSheetItem("Copy title to clipboard", "icon_copy", vm.CopyTitleToClipboardCommand));
        DetailsSheet.Open("Share", vm.Title, rows);
    }

    private void OnSynopsisTapped(object sender, TappedEventArgs e) => Vm?.SetSynopsisExpanded();

    /// <summary>
    ///     Opens the cover at its original size, with the save action.
    /// </summary>
    private void OnPosterTapped(object sender, TappedEventArgs e)
    {
        var vm = Vm;
        if (vm == null || string.IsNullOrWhiteSpace(vm.DetailImage))
            return;
        ImageViewer.Show(vm.DetailImage, vm.Title);
    }
    private void OnMoreInfoTapped(object sender, TappedEventArgs e) => Vm?.SetMoreInfoExpanded();

    private void OnToggleFillerTapped(object sender, TappedEventArgs e)
    {
        _hideFiller = !_hideFiller;
        RefreshDisplayedEpisodes();
        NotifyStateProperties();
    }

    private void OnToggleEpisodeSortTapped(object sender, TappedEventArgs e)
    {
        var current = _episodeSortDescending ?? IsNaturalDescending();
        _episodeSortDescending = !current;
        RefreshDisplayedEpisodes();
        NotifyStateProperties();
    }

    private async void OnExternalLinkTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is string url && !string.IsNullOrWhiteSpace(url))
            try { await Launcher.Default.OpenAsync(url); } catch { }
    }

    private async void OnChipTapped(object sender, TappedEventArgs e)
    {
        if ((sender as Border)?.BindingContext is not DetailChipViewModel chip || !chip.IsNavigable)
            return;
        var mode = chip.Genre.HasValue ? (int)AnimeListWorkModes.AnimeByGenre : (int)AnimeListWorkModes.AnimeByStudio;
        var type = chip.Genre.HasValue ? chip.Genre.Value.ToString() : chip.Studio?.ToString() ?? string.Empty;
        try { await Shell.Current.GoToAsync($"animelist?mode={mode}&type={Uri.EscapeDataString(type)}"); } catch { }
    }

    public EpisodeScoreChartDrawable EpisodeChartDrawable { get; } = new();
    private bool _showEpisodeScoreChart;
    private readonly MALPlus.XShared.Comm.Anime.AnimeEpisodesQuery _episodeHistoryQuery = new();
    private CancellationTokenSource _episodeHistoryCts;
    private AnimeEpisode _analyticsEpisode;

    public bool HasEpisodeScores => Vm?.Episodes?.Count(e => e != null && e.HasScore) >= 2;
    public bool ShowEpisodeScoreChart => _showEpisodeScoreChart && HasEpisodeScores;
    public Color EpisodeStatsToggleBg => ShowEpisodeScoreChart ? Color.FromArgb("#330066FF") : Color.FromArgb("#1AFFFFFF");
    public Color EpisodeStatsToggleStroke => ShowEpisodeScoreChart ? Color.FromArgb("#0066FF") : Color.FromArgb("#33FFFFFF");

    public string EpisodeChartSummary
    {
        get
        {
            var scored = DisplayedEpisodes.Where(e => e != null && e.HasScore).ToList();
            if (scored.Count == 0)
                return string.Empty;
            var avg = scored.Average(e => e.Score!.Value);
            var peak = scored.OrderByDescending(e => e.Score!.Value).First();
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Avg ★ {avg:0.00} · Peak Ep {peak.EpisodeId} ({peak.Score.Value:0.00})");
        }
    }

    private void OnToggleEpisodeStatsTapped(object sender, TappedEventArgs e)
    {
        _showEpisodeScoreChart = !_showEpisodeScoreChart;
        OnPropertyChanged(nameof(ShowEpisodeScoreChart));
        OnPropertyChanged(nameof(EpisodeStatsToggleBg));
        OnPropertyChanged(nameof(EpisodeStatsToggleStroke));
        UpdateEpisodeScoreChart();
    }

    private void UpdateEpisodeScoreChart()
    {
        EpisodeChartDrawable.SetEpisodes(DisplayedEpisodes);
        OnPropertyChanged(nameof(EpisodeChartSummary));
        EpisodeScoreChart?.Invalidate();
    }

    private async void OnEpisodeChartTapped(object sender, TappedEventArgs e)
    {
        if (EpisodeScoreChart == null)
            return;
        var pos = e.GetPosition(EpisodeScoreChart);
        if (!pos.HasValue)
            return;
        var ep = EpisodeChartDrawable.HitTest((float)pos.Value.X, (float)pos.Value.Y);
        if (ep != null)
            await OpenEpisodeAnalyticsAsync(ep);
    }

    private async void OnEpisodeStatsTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode)
            return;
        await OpenEpisodeAnalyticsAsync(episode);
    }

    private void OnCloseEpisodeAnalyticsTapped(object sender, TappedEventArgs e)
    {
        _episodeHistoryCts?.Cancel();
        EpisodeAnalyticsOverlay.IsVisible = false;
    }

    private async void OnEpStatsOpenForumTapped(object sender, TappedEventArgs e)
    {
        var ep = _analyticsEpisode;
        EpisodeAnalyticsOverlay.IsVisible = false;
        await OpenEpisodeForumAsync(ep);
    }

    private async Task OpenEpisodeAnalyticsAsync(AnimeEpisode episode)
    {
        if (episode == null || Vm == null)
            return;

        _analyticsEpisode = episode;
        _episodeHistoryCts?.Cancel();
        _episodeHistoryCts?.Dispose();
        _episodeHistoryCts = new CancellationTokenSource();
        var token = _episodeHistoryCts.Token;

        EpStatsHeaderLabel.Text = $"Ep {episode.EpisodeId} · {episode.Title}";
        EpStatsSubheaderLabel.Text = episode.HasAiredLabel ? $"Aired {episode.AiredLabel}" : "Episode analytics";
        EpStatsScorePill.Text = episode.HasScore
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {episode.Score.Value:0.00} / 5")
            : "No score";

        if (episode.Replies.HasValue && episode.Replies.Value > 0)
        {
            EpStatsRepliesPill.Text = $"{episode.Replies.Value:N0} replies";
            EpStatsRepliesBorder.IsVisible = true;
        }
        else
        {
            EpStatsRepliesBorder.IsVisible = false;
        }

        EpStatsVotesBorder.IsVisible = false;
        EpStatsVoteBars.Children.Clear();
        EpStatsHistoryRows.Children.Clear();
        EpStatsVotesSection.IsVisible = false;
        EpStatsHistorySection.IsVisible = false;
        EpStatsEmptyLabel.IsVisible = false;

        if (!string.IsNullOrWhiteSpace(episode.Synopsis))
        {
            EpStatsSynopsisLabel.Text = episode.Synopsis;
            EpStatsSynopsisLabel.IsVisible = true;
        }
        else
        {
            EpStatsSynopsisLabel.IsVisible = false;
        }

        EpStatsForumButton.IsVisible = !string.IsNullOrWhiteSpace(episode.ForumUrl);
        EpStatsLoadingRow.IsVisible = true;
        EpisodeAnalyticsOverlay.IsVisible = true;

        try
        {
            var history = await _episodeHistoryQuery.GetEpisodeHistoryAsync(Vm.Id, episode.EpisodeId, token);
            if (token.IsCancellationRequested)
                return;

            EpStatsLoadingRow.IsVisible = false;

            if (history == null || history.Count == 0)
            {
                EpStatsEmptyLabel.IsVisible = true;
                return;
            }

            var latestVotes = history.FirstOrDefault(h => h.Votes != null && h.Votes.Scores.Count > 0)?.Votes;
            if (latestVotes != null)
            {
                EpStatsVotesPill.Text = $"{latestVotes.Total:N0} votes";
                EpStatsVotesBorder.IsVisible = true;
                EpStatsVotesTitle.Text = $"Vote distribution ({latestVotes.Total:N0} votes)";
                EpStatsVotesSection.IsVisible = true;

                foreach (var bucket in latestVotes.Scores.OrderByDescending(b => b.Score))
                    EpStatsVoteBars.Children.Add(AnimeDetailsPage.BuildVoteBarRow(bucket.Score, bucket.Votes, bucket.Percentage));
            }

            var timeline = history.Take(8).ToList();
            if (timeline.Count > 0)
            {
                EpStatsHistorySection.IsVisible = true;
                foreach (var entry in timeline)
                    EpStatsHistoryRows.Children.Add(AnimeDetailsPage.BuildHistoryRow(entry));
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            EpStatsLoadingRow.IsVisible = false;
            EpStatsEmptyLabel.IsVisible = true;
        }
    }

    private async Task OpenEpisodeForumAsync(AnimeEpisode ep)
    {
        if (ep == null || string.IsNullOrWhiteSpace(ep.ForumUrl))
            return;
        var m = System.Text.RegularExpressions.Regex.Match(ep.ForumUrl, @"(?:topicid|topic)=([0-9]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
            try { await Shell.Current.GoToAsync($"forumtopic?id={m.Groups[1].Value}"); } catch { }
    }

    private async void OnMangaAuthorTapped(object sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is AnimeDetailsPageViewModel.MangaAuthorProfile author && author.Id > 0)
            try { await Shell.Current.GoToAsync($"staff?id={author.Id}"); } catch { }
    }

    private async void OnMangaAuthorWorkTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if ((sender as BindableObject)?.BindingContext is not AnimeLightEntry work || work.Id <= 0)
                return;
            var args = new AnimeDetailsPageNavigationArgs(work.Id, work.Title, null, null, null)
            {
                AnimeMode = work.IsAnime
            };
            await Shell.Current.GoToAsync("details", new Dictionary<string, object> { ["Args"] = args });
        }
        catch { }
    }

    private async void OnEpisodeTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode ep)
            return;
        if (!string.IsNullOrWhiteSpace(ep.ForumUrl))
            await OpenEpisodeForumAsync(ep);
        else if (ep.HasScore)
            await OpenEpisodeAnalyticsAsync(ep);
    }

    private void OnReviewMoreClicked(object sender, EventArgs e)
    {
        var review = (sender as Button)?.CommandParameter as AnimeReviewData
                     ?? (sender as Element)?.BindingContext as AnimeReviewData;
        if (review != null && review.ReviewToggleVisible)
            review.IsExpanded = !review.IsExpanded;
    }

    private async void OnRecommendationTapped(object sender, TappedEventArgs e)
        => await NavigateToRelatedItem(e.Parameter as IDetailsPageArgs);

    private async void OnRelatedCardTapped(object sender, TappedEventArgs e)
    {
        if ((sender as VisualElement)?.BindingContext is IDetailsPageArgs item)
            await NavigateToRelatedItem(item);
    }

    private async Task NavigateToRelatedItem(IDetailsPageArgs item)
    {
        if (item == null || item.Id <= 0)
            return;
        var animeMode = item.Type != RelatedItemType.Manga;
        MauiDetailsNavigationHandoff.Set(new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, null, null)
        {
            AnimeMode = animeMode,
            Source = PageIndex.PageAnimeDetails,
            SourceTabIndex = Vm?.DetailsPivotSelectedIndex ?? 0
        });
        var title = Uri.EscapeDataString(item.Title ?? string.Empty);
        var route = animeMode ? $"animedetails?id={item.Id}&title={title}" : $"animedetails?id={item.Id}&title={title}&manga=true";
        try { await Shell.Current.GoToAsync(route); } catch { }
    }

    private async void OnAnimeCharacterTapped(object sender, TappedEventArgs e)
    {
        var card = (e?.Parameter as AnimeDetailsPage.AnimeCharacterCard)
                   ?? (sender as BindableObject)?.BindingContext as AnimeDetailsPage.AnimeCharacterCard;
        if (int.TryParse(card?.AnimeCharacter?.Data?.Id, out var id) && id > 0)
            try { await Shell.Current.GoToAsync($"character?id={id}"); } catch { }
    }

    private async void OnMangaCharacterTapped(object sender, TappedEventArgs e)
    {
        var card = (e?.Parameter as AnimeDetailsPage.MangaCharacterCard)
                   ?? (sender as BindableObject)?.BindingContext as AnimeDetailsPage.MangaCharacterCard;
        if (int.TryParse(card?.Id, out var id) && id > 0)
            try { await Shell.Current.GoToAsync($"character?id={id}"); } catch { }
    }

    private async void OnJapaneseVoiceTapped(object sender, TappedEventArgs e)
    {
        var raw = e?.Parameter?.ToString()
                  ?? ((sender as BindableObject)?.BindingContext as AnimeDetailsPage.AnimeCharacterCard)?.JapaneseVoice?.Data?.Id;
        if (int.TryParse(raw, out var id) && id > 0)
            try { await Shell.Current.GoToAsync($"staff?id={id}"); } catch { }
    }

    private async void OnStaffItemTapped(object sender, TappedEventArgs e)
    {
        var card = (e?.Parameter as AnimeDetailsPage.StaffCard)
                   ?? (sender as BindableObject)?.BindingContext as AnimeDetailsPage.StaffCard;
        if (int.TryParse(card?.Id, out var id) && id > 0)
            try { await Shell.Current.GoToAsync($"staff?id={id}"); } catch { }
    }

    private async Task ResolveOpEdAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Vm == null)
            return;
        try
        {
            var isOp = Vm.OPs.Contains(text);
            var sequence = AnimeThemesHelper.ParseSequence(text);
            var song = AnimeThemesHelper.ExtractOpEdSong(text);
            var query = AnimeThemesHelper.BuildOpEdSearchQuery(text);
            var entryId = Vm.Id;

            var request = new ThemeRequest(entryId, isOp, sequence, query, song, text, Vm.OpEdThemes);
            _currentThemeRequest = request;
            _themeFallbackAttempted = false;
            HideFallbackNotice();

            ShowVideoLoading();
            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={entryId} reason={resolution.Reason}");
                HideVideoOverlay();
                await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                if (resolution.IsFallback)
                    ShowFallbackNotice(resolution.Source);
                ShowVideoOverlay(resolution.Url);
                return;
            }

            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(
                new Uri("https://www.youtube.com/results?search_query=" + System.Net.WebUtility.UrlEncode(query)));
        }
        catch (Exception ex)
        {
            MALPlus.Services.AppLog.Warn("Themes", "ResolveOpEdAsync: " + ex.GetType().Name);
            HideVideoOverlay();
        }
    }

    private void ShowFallbackNotice(ThemeSource source)
    {
        if (FallbackNotice == null)
            return;
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = new CancellationTokenSource();
        var token = _fallbackNoticeCts.Token;
        FallbackNotice.Text = source == ThemeSource.YouTubeSearch
            ? "AnimeThemes is unavailable. Showing YouTube search results."
            : "AnimeThemes is unavailable. Using YouTube instead.";
        FallbackNotice.IsVisible = true;
        _ = HideFallbackNoticeAfterDelayAsync(token);
    }

    private async Task HideFallbackNoticeAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(5000, token);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!token.IsCancellationRequested && FallbackNotice != null)
                    FallbackNotice.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HideFallbackNotice()
    {
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = null;
        if (FallbackNotice != null)
            FallbackNotice.IsVisible = false;
    }

    private async Task FallbackToYouTubeAsync(string reason)
    {
        if (_themeFallbackAttempted || _currentThemeRequest == null)
            return;
        _themeFallbackAttempted = true;
        MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={_currentThemeRequest.MalId} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(_currentThemeRequest, _currentVideoUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            MALPlus.Services.AppLog.Warn("Themes", $"alternative malId={_currentThemeRequest.MalId} reason={alternative.Reason}");
            ShowVideoOverlay(alternative.Url);
            return;
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(_currentThemeRequest, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            HideVideoOverlay();
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return;
        }

        if (!string.IsNullOrEmpty(resolution.Url))
        {
            if (resolution.IsFallback)
                ShowFallbackNotice(resolution.Source);
            ShowVideoOverlay(resolution.Url);
            return;
        }

        HideVideoOverlay();
    }

    private void OnVideoPlaybackError(string url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                url = _currentVideoUrl;
            if (string.IsNullOrWhiteSpace(url) || url != _currentVideoUrl)
                return;

            _videoRetry.NoteFailed(url);
            var delay = _videoRetry.DelayFor(url);
            if (!delay.HasValue)
            {
                if (VideoWebViewHelper.IsDirectMedia(url))
                {
                    _ = FallbackToYouTubeAsync($"webview:{url}");
                    return;
                }

                MALPlus.Services.AppLog.Warn("Themes", "giving up on " + url);
                HideVideoOverlay();
                return;
            }

            MALPlus.Services.AppLog.Warn("Themes", $"refused, retrying in {delay.Value.TotalSeconds}s: {url}");
            ShowVideoLoading();
            _ = RetryVideoAsync(url, delay.Value);
        }
        catch (Exception ex)
        {
            MALPlus.Services.AppLog.Warn("Themes", "OnVideoPlaybackError: " + ex.GetType().Name);
        }
    }

    private void OnVideoPlaybackStarted(string url)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(url) && url == _currentVideoUrl)
                _videoRetry.NotePlaying(url);
        }
        catch
        {
        }
    }

    private async Task RetryVideoAsync(string url, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay);
            if (VideoOverlay == null || !VideoOverlay.IsVisible || _currentVideoUrl != url)
                return;
            var webView = EnsureVideoWebView();
            VideoWebViewHelper.Resume(webView.Handler?.PlatformView as global::Android.Views.View);
            VideoWebViewHelper.LoadSource(webView, url);
        }
        catch (Exception ex)
        {
            MALPlus.Services.AppLog.Warn("Themes", "RetryVideo: " + ex.GetType().Name);
        }
    }

    private WebView EnsureVideoWebView()
    {
        if (_videoWebView != null)
            return _videoWebView;
        _videoWebView = new WebView
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Black
        };
        Grid.SetRow(_videoWebView, 0);
        Grid.SetRowSpan(_videoWebView, 2);
        _videoWebView.ZIndex = 1;
#if WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(_videoWebView);
#endif
        VideoOverlay.Add(_videoWebView);
        return _videoWebView;
    }

    private void ShowVideoLoading()
    {
        if (VideoOverlay == null)
            return;
        var webView = EnsureVideoWebView();
        VideoOverlay.IsVisible = true;
        VideoOverlayInsets.ExtendUnderBars(VideoOverlay);
        webView.IsVisible = true;
        VideoWebViewHelper.AttachDesktopAutoHideControls(VideoOverlay, OverlayControls, webView);
        VideoWebViewHelper.ShowDesktopControlsTemporarily(OverlayControls);
        VideoWebViewHelper.LoadLoadingHtml(webView);
    }

    private void ShowVideoOverlay(string url)
    {
        if (VideoOverlay == null || string.IsNullOrWhiteSpace(url))
            return;
        _currentVideoUrl = url;
        var webView = EnsureVideoWebView();
        VideoOverlay.IsVisible = true;
        VideoOverlayInsets.ExtendUnderBars(VideoOverlay);
        webView.IsVisible = true;
        VideoWebViewHelper.AttachDesktopAutoHideControls(VideoOverlay, OverlayControls, webView);
        VideoWebViewHelper.ShowDesktopControlsTemporarily(OverlayControls);
        VideoWebViewHelper.LoadSource(webView, url);
    }

    private void HideVideoOverlay()
    {
        if (VideoOverlay == null || !VideoOverlay.IsVisible)
            return;
        if (_videoWebView != null)
        {
            VideoWebViewHelper.StopMediaAndClear(_videoWebView);
            _videoWebView.IsVisible = false;
            VideoOverlay.Remove(_videoWebView);
            _videoWebView.Handler?.DisconnectHandler();
            _videoWebView = null;
        }
        VideoOverlay.IsVisible = false;
        HideFallbackNotice();
        VideoOverlayInsets.RestoreUnderBars(VideoOverlay);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        var span = width >= 920 ? 2 : 1;
        if (AnimeCharactersGridLayout != null && AnimeCharactersGridLayout.Span != span)
            AnimeCharactersGridLayout.Span = span;
        if (MangaCharactersGridLayout != null && MangaCharactersGridLayout.Span != span)
            MangaCharactersGridLayout.Span = span;
    }

    internal bool TryCloseTopOverlay()
    {
        if (ImageViewer != null && ImageViewer.IsOpen)
        {
            ImageViewer.Hide();
            return true;
        }
        if (VideoOverlay != null && VideoOverlay.IsVisible)
        {
            HideVideoOverlay();
            return true;
        }
        if (DetailsSheet != null && DetailsSheet.IsVisible)
        {
            DetailsSheet.Dismiss();
            return true;
        }
        return false;
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (Vm == null || direction == 0)
            return false;
        if ((ImageViewer?.IsOpen ?? false) || (VideoOverlay?.IsVisible ?? false) || (DetailsSheet?.IsVisible ?? false))
            return false;

        var step = direction > 0 ? 1 : -1;
        var idx = Vm.DetailsPivotSelectedIndex + step;
        while (idx >= 0 && idx <= 7)
        {
            if (IsTabVisible(idx))
            {
                Vm.DetailsPivotSelectedIndex = idx;
                _lastTabIndex = idx;
                try { Settings.DetailsLastTab = idx; } catch { }
                ApplyTabActiveState();
                _ = EnsureTabLoadedAsync(idx);
                return true;
            }
            idx += step;
        }
        return false;
    }

    private void CloseVideoOverlay(object sender, TappedEventArgs e) => HideVideoOverlay();

    private async void OnRandomFiltersTapped(object sender, EventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try { await RandomDiscoveryService.EditFilterAsync(string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase)); }
        finally { _randomBusy = false; }
    }

    private async void OnRandomRerollTapped(object sender, EventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try
        {
            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            if (Vm != null)
                Vm.LoadingGlobal = true;
            var item = await RandomDiscoveryService.PickRandomAsync(isManga, excludeId: _initializedId);
            if (item == null)
            {
                if (Vm != null)
                    Vm.LoadingGlobal = false;
                await OptionsSheetHost.ConfirmAsync("", "Nothing matched those filters.", "OK");
                return;
            }
            AnimeTitle = item.Title ?? string.Empty;
            InitialTabIndex = 0;
            _lastTabIndex = 0;
            MalId = item.Id.ToString();
        }
        finally
        {
            _randomBusy = false;
        }
    }

    private void NotifyStateProperties()
    {
        OnPropertyChanged(nameof(GeneralErrorText));
        OnPropertyChanged(nameof(GeneralErrorVisible));
        OnPropertyChanged(nameof(GeneralContentVisible));
        OnPropertyChanged(nameof(GeneralSynopsisEmptyVisible));
        OnPropertyChanged(nameof(DetailsContentVisible));
        OnPropertyChanged(nameof(HasFillerEpisodes));
        OnPropertyChanged(nameof(FilterFillerButtonText));
        OnPropertyChanged(nameof(EpisodeSortButtonText));
        OnPropertyChanged(nameof(EpisodesEmptyVisible));
        OnPropertyChanged(nameof(EpisodesSummary));
        OnPropertyChanged(nameof(HasEpisodeScores));
        OnPropertyChanged(nameof(HasEpisodeRanges));
        OnPropertyChanged(nameof(RelatedCardHeight));
        OnPropertyChanged(nameof(ShowEpisodeScoreChart));
        OnPropertyChanged(nameof(EpisodeStatsToggleBg));
        OnPropertyChanged(nameof(EpisodeStatsToggleStroke));
        OnPropertyChanged(nameof(EpisodeChartSummary));
        OnPropertyChanged(nameof(ReviewsEmptyVisible));
        OnPropertyChanged(nameof(RecommendationsEmptyVisible));
        OnPropertyChanged(nameof(RelatedEmptyVisible));
        OnPropertyChanged(nameof(CharactersEmptyVisible));
        OnPropertyChanged(nameof(StaffEmptyVisible));
    }
}

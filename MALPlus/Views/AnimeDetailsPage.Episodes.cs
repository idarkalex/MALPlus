using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    private bool _hideFiller;

    private void OnToggleFillerTapped(object sender, TappedEventArgs e)
    {
        HideFiller = !HideFiller;
    }

    public SmartObservableCollection<EpisodeRangeItem> EpisodeRanges { get; } = new();
    private EpisodeRangeItem _selectedRange;
    public EpisodeRangeItem SelectedRange
    {
        get => _selectedRange;
        private set
        {
            if (_selectedRange == value) return;
            if (_selectedRange != null) _selectedRange.IsSelected = false;
            _selectedRange = value;
            if (_selectedRange != null) _selectedRange.IsSelected = true;
            OnPropertyChanged(nameof(SelectedRange));
            NotifyRangeProperties();
        }
    }

    public bool HasEpisodeRanges => EpisodeRanges.Count > 1;
    public bool HasPrevRange => EpisodeRanges.Count > 1 && SelectedRange != null && EpisodeRanges.IndexOf(SelectedRange) > 0;
    public bool HasNextRange => EpisodeRanges.Count > 1 && SelectedRange != null && EpisodeRanges.IndexOf(SelectedRange) < EpisodeRanges.Count - 1;

    public string PrevRangeButtonText
    {
        get
        {
            if (!HasPrevRange) return string.Empty;
            var idx = EpisodeRanges.IndexOf(SelectedRange);
            return idx > 0 ? $"← {EpisodeRanges[idx - 1].DisplayText}" : string.Empty;
        }
    }

    public string NextRangeButtonText
    {
        get
        {
            if (!HasNextRange) return string.Empty;
            var idx = EpisodeRanges.IndexOf(SelectedRange);
            return idx >= 0 && idx < EpisodeRanges.Count - 1 ? $"{EpisodeRanges[idx + 1].DisplayText} →" : string.Empty;
        }
    }

    public string EpisodesRangeSummary
    {
        get
        {
            var source = GetActiveEpisodesSource();
            var visibleCount = source?.Count ?? 0;
            var rawCount = Vm?.Episodes?.Count ?? 0;
            var airedCount = rawCount > 0 ? rawCount : visibleCount;
            var knownTotal = Vm?.AllEpisodes ?? 0;
            var total = Math.Max(visibleCount, Math.Max(knownTotal, Vm?.EstimatedTotalEpisodes ?? 0));
            if (total == 0) return string.Empty;

            var isAiring = IsNaturalDescending();
            if (!HasEpisodeRanges || SelectedRange == null)
            {
                if (isAiring)
                {
                    if (knownTotal > 0 && airedCount < knownTotal)
                        return $"{airedCount} of {knownTotal} episodes aired";
                    if (knownTotal == 0 && airedCount > 0)
                        return $"{airedCount} episodes aired";
                }
                return $"{total} episodes";
            }

            if (DisplayedEpisodes.Count == 0 && visibleCount < total)
                return $"Loading {SelectedRange.DisplayText}...";

            if (isAiring)
            {
                if (knownTotal > 0 && airedCount < knownTotal)
                    return $"Episodes {SelectedRange.DisplayText} · {airedCount} of {knownTotal} aired";
                if (knownTotal == 0 && airedCount > 0)
                    return $"Episodes {SelectedRange.DisplayText} · {airedCount} aired";
            }

            return $"Episodes {SelectedRange.DisplayText} of {total}";
        }
    }

    private bool? _episodeSortDescending;
    public string EpisodeSortButtonText => (_episodeSortDescending ?? IsNaturalDescending()) ? "⇅ Newest" : "⇅ Oldest";

    private bool IsNaturalDescending()
    {
        return string.Equals(Vm?.Status, "Currently Airing", StringComparison.OrdinalIgnoreCase);
    }

    private void OnToggleEpisodeSortTapped(object sender, TappedEventArgs e)
    {
        var current = _episodeSortDescending ?? IsNaturalDescending();
        _episodeSortDescending = !current;
        OnPropertyChanged(nameof(EpisodeSortButtonText));
        if (SelectedRange != null)
            PopulateRangeEpisodes(SelectedRange);
        else
            RefreshDisplayedEpisodes(false);
    }

    private void OnEpisodeRangeTapped(object sender, TappedEventArgs e)
    {
        var range = e.Parameter as EpisodeRangeItem ?? (sender as VisualElement)?.BindingContext as EpisodeRangeItem;
        if (range != null)
        {
            SelectRange(range, false);
        }
    }

    private void OnNextRangeTapped(object sender, TappedEventArgs e)
    {
        if (!HasNextRange || SelectedRange == null) return;
        var idx = EpisodeRanges.IndexOf(SelectedRange);
        if (idx >= 0 && idx < EpisodeRanges.Count - 1)
        {
            SelectRange(EpisodeRanges[idx + 1], true);
        }
    }

    private void OnPrevRangeTapped(object sender, TappedEventArgs e)
    {
        if (!HasPrevRange || SelectedRange == null) return;
        var idx = EpisodeRanges.IndexOf(SelectedRange);
        if (idx > 0)
        {
            SelectRange(EpisodeRanges[idx - 1], true);
        }
    }

    private void SelectRange(EpisodeRangeItem range, bool scrollToTop = true)
    {
        if (range == null) return;
        SelectedRange = range;
        PopulateRangeEpisodes(range);
        ScrollRangePillIntoView(range);
        if (scrollToTop && PageScroll != null)
        {
            _ = SafeScrollToAsync(PageScroll, 0, HeroExpandedHeight, true);
        }
    }

    private ScrollView _episodeRangesScroll;
    private GraphicsView _episodeScoreChart;

    private void BindLazyEpisodeControls(View episodesPanel)
    {
        _episodeRangesScroll = episodesPanel.FindByName<ScrollView>("EpisodeRangesScroll");
        _episodeScoreChart = episodesPanel.FindByName<GraphicsView>("EpisodeScoreChart");
    }

    private void ScrollRangePillIntoView(EpisodeRangeItem range)
    {
        if (_episodeRangesScroll == null || range == null) return;
        var idx = EpisodeRanges.IndexOf(range);
        if (idx < 0) return;
        var targetX = Math.Max(0, idx * 86 - 40);
        _ = SafeScrollToAsync(_episodeRangesScroll, targetX, 0, true);
    }

    private void PopulateRangeEpisodes(EpisodeRangeItem range)
    {
        var source = GetActiveEpisodesSource();
        if (source == null)
        {
            DisplayedEpisodes.Clear();
            return;
        }

        IEnumerable<AnimeEpisode> items;
        if (range != null)
        {
            items = source.Where(ep => ep.EpisodeId >= range.StartEpisode && ep.EpisodeId <= range.EndEpisode);
        }
        else
        {
            items = source;
        }

        MarkTopEpisodes(source);

        var descending = _episodeSortDescending ?? IsNaturalDescending();
        var ordered = descending
            ? items.OrderByDescending(ep => ep.EpisodeId)
            : items.OrderBy(ep => ep.EpisodeId);

        DisplayedEpisodes.ReplaceRange(ordered);
        UpdateEpisodeScoreChart();
    }

    private static void MarkTopEpisodes(IList<AnimeEpisode> episodes)
    {
        if (episodes == null || episodes.Count == 0)
            return;

        var scored = episodes.Where(e => e != null && e.HasScore).ToList();
        if (scored.Count < 3)
        {
            foreach (var ep in episodes)
                if (ep != null) ep.IsTopEpisode = false;
            return;
        }

        // Highlight up to top 3 highest-rated episodes (minimum threshold 4.20, or the #1 peak if >= 3.80)
        var maxSlots = Math.Min(3, Math.Max(1, scored.Count / 6));
        var topIds = scored
            .OrderByDescending(e => e.Score!.Value)
            .ThenByDescending(e => e.Replies ?? 0)
            .Where((e, idx) => idx == 0 ? e.Score!.Value >= 3.80 : e.Score!.Value >= 4.20)
            .Take(maxSlots)
            .Select(e => e.EpisodeId)
            .ToHashSet();

        foreach (var ep in episodes)
        {
            if (ep != null)
                ep.IsTopEpisode = topIds.Contains(ep.EpisodeId);
        }
    }

    private void RebuildEpisodeRanges()
    {
        var source = GetActiveEpisodesSource();
        if (source == null || source.Count == 0)
        {
            EpisodeRanges.Clear();
            SelectedRange = null;
            DisplayedEpisodes.Clear();
            NotifyRangeProperties();
            return;
        }

        int minId = int.MaxValue;
        int maxId = int.MinValue;
        var episodeIdSet = new HashSet<int>();
        foreach (var ep in source)
        {
            var id = (int)ep.EpisodeId;
            if (id > 0)
            {
                if (id < minId) minId = id;
                if (id > maxId) maxId = id;
                episodeIdSet.Add(id);
            }
        }
        if (minId == int.MaxValue) minId = 1;
        if (maxId == int.MinValue) maxId = source.Count;

        var knownTotal = Math.Max(Vm?.AllEpisodes ?? 0, Vm?.EstimatedTotalEpisodes ?? 0);
        maxId = Math.Max(maxId, knownTotal);

        if (maxId <= EpisodeRangeSize)
        {
            EpisodeRanges.Clear();
            SelectedRange = null;
            PopulateRangeEpisodes(null);
            NotifyRangeProperties();
            return;
        }

        var isBackfilling = source.Count < maxId;
        var newRanges = new List<EpisodeRangeItem>();
        for (var start = 1; start <= maxId; start += EpisodeRangeSize)
        {
            var end = Math.Min(start + EpisodeRangeSize - 1, maxId);
            bool hasAny = isBackfilling;
            if (!hasAny)
            {
                for (var checkId = start; checkId <= end; checkId++)
                {
                    if (episodeIdSet.Contains(checkId))
                    {
                        hasAny = true;
                        break;
                    }
                }
            }
            if (hasAny)
            {
                newRanges.Add(new EpisodeRangeItem { StartEpisode = start, EndEpisode = end });
            }
        }

        var rangesChanged = newRanges.Count != EpisodeRanges.Count;
        if (!rangesChanged)
        {
            for (var i = 0; i < newRanges.Count; i++)
            {
                if (newRanges[i].StartEpisode != EpisodeRanges[i].StartEpisode ||
                    newRanges[i].EndEpisode != EpisodeRanges[i].EndEpisode)
                {
                    rangesChanged = true;
                    break;
                }
            }
        }

        if (rangesChanged)
        {
            EpisodeRanges.ReplaceRange(newRanges);
        }

        EpisodeRangeItem targetRange = null;
        if (_selectedRange != null)
        {
            targetRange = EpisodeRanges.FirstOrDefault(r => r.StartEpisode == _selectedRange.StartEpisode);
        }

        if (targetRange == null)
        {
            var myWatched = Vm?.MyEpisodes ?? 0;
            if (myWatched > 0 && myWatched <= maxId)
            {
                targetRange = EpisodeRanges.FirstOrDefault(r => myWatched >= r.StartEpisode && myWatched <= r.EndEpisode);
            }

            if (targetRange == null)
            {
                if (IsNaturalDescending())
                {
                    targetRange = EpisodeRanges.LastOrDefault();
                }
                else
                {
                    targetRange = EpisodeRanges.FirstOrDefault();
                }
            }
        }

        SelectRange(targetRange ?? EpisodeRanges.FirstOrDefault(), false);
        if (targetRange != null)
        {
            Dispatcher.Dispatch(() => ScrollRangePillIntoView(targetRange));
        }
        NotifyRangeProperties();
    }

    private void NotifyRangeProperties()
    {
        OnPropertyChanged(nameof(HasEpisodeRanges));
        OnPropertyChanged(nameof(HasPrevRange));
        OnPropertyChanged(nameof(HasNextRange));
        OnPropertyChanged(nameof(PrevRangeButtonText));
        OnPropertyChanged(nameof(NextRangeButtonText));
        OnPropertyChanged(nameof(EpisodesRangeSummary));
        OnPropertyChanged(nameof(EpisodeSortButtonText));
        OnPropertyChanged(nameof(HasEpisodeScores));
        OnPropertyChanged(nameof(ShowEpisodeScoreChart));
        OnPropertyChanged(nameof(EpisodeStatsToggleBg));
        OnPropertyChanged(nameof(EpisodeStatsToggleStroke));
        OnPropertyChanged(nameof(EpisodeChartSummary));
    }

    public EpisodeScoreChartDrawable EpisodeChartDrawable { get; } = new();
    private bool _showEpisodeScoreChart;
    private Grid _episodeAnalyticsOverlay;
    private EpisodeAnalyticsOverlay _episodeAnalyticsSheet;
    private EpisodeAnalyticsController _analytics;
    private EpisodeAnalyticsController Analytics => _analytics ??= EnsureEpisodeAnalyticsController();

    private EpisodeAnalyticsController EnsureEpisodeAnalyticsController()
    {
        if (_episodeAnalyticsOverlay == null)
        {
            _episodeAnalyticsSheet = new EpisodeAnalyticsOverlay
            {
                SheetMaxWidth = 480,
                SheetPadding = new Thickness(16),
                ScrollMaxHeight = 560,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Fill
            };
            _episodeAnalyticsOverlay = new Grid
            {
                ZIndex = 310,
                IsVisible = false,
                BackgroundColor = Color.FromArgb("#99000000"),
                Padding = new Thickness(16, 28),
                Children = { _episodeAnalyticsSheet }
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += OnCloseEpisodeAnalyticsTapped;
            _episodeAnalyticsOverlay.GestureRecognizers.Add(tap);
            PageRoot?.Children.Add(_episodeAnalyticsOverlay);
        }
        return new EpisodeAnalyticsController(_episodeAnalyticsOverlay, _episodeAnalyticsSheet);
    }

    public bool HasEpisodeScores => Vm?.Episodes?.Count(e => e != null && e.HasScore) >= 2;
    public bool ShowEpisodeScoreChart => _showEpisodeScoreChart && HasEpisodeScores;
    public Color EpisodeStatsToggleBg => ShowEpisodeScoreChart ? Services.ThemeService.CurrentAccentSoft : Color.FromArgb("#1AFFFFFF");
    public Color EpisodeStatsToggleStroke => ShowEpisodeScoreChart ? Services.ThemeService.CurrentAccent : Color.FromArgb("#33FFFFFF");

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
        _episodeScoreChart?.Invalidate();
    }

    private async void OnEpisodeChartTapped(object sender, TappedEventArgs e)
    {
        if (_episodeScoreChart == null)
            return;
        var pos = e.GetPosition(_episodeScoreChart);
        if (!pos.HasValue)
            return;
        var ep = EpisodeChartDrawable.HitTest((float)pos.Value.X, (float)pos.Value.Y);
        if (ep != null && Vm != null)
            await Analytics.OpenAsync(ep, Vm.Id);
    }
}

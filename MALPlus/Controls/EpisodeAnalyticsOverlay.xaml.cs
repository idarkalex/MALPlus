using Microsoft.Maui.Controls;

namespace MALPlus.Controls;

/// <summary>
///     The episode analytics sheet shared by the mobile and desktop details pages: vote
///     distribution, recent history and the forum shortcut for one episode. The pages keep
///     only the backdrop grid (positioning, tap-outside-to-close) and host this sheet inside
///     it; <c>MALPlus.Services.EpisodeAnalyticsController</c> drives the contents through
///     the element properties below. Sheet size differs per host and is set from XAML.
/// </summary>
public partial class EpisodeAnalyticsOverlay : ContentView
{
    public static readonly BindableProperty SheetMaxWidthProperty = BindableProperty.Create(
        nameof(SheetMaxWidth), typeof(double), typeof(EpisodeAnalyticsOverlay), 480d,
        propertyChanged: (b, _, v) =>
        {
            if (b is EpisodeAnalyticsOverlay c)
                c.Sheet.MaximumWidthRequest = (double)v;
        });

    public static readonly BindableProperty SheetPaddingProperty = BindableProperty.Create(
        nameof(SheetPadding), typeof(Thickness), typeof(EpisodeAnalyticsOverlay), new Thickness(16),
        propertyChanged: (b, _, v) =>
        {
            if (b is EpisodeAnalyticsOverlay c)
                c.Sheet.Padding = (Thickness)v;
        });

    public static readonly BindableProperty ScrollMaxHeightProperty = BindableProperty.Create(
        nameof(ScrollMaxHeight), typeof(double), typeof(EpisodeAnalyticsOverlay), 560d,
        propertyChanged: (b, _, v) =>
        {
            if (b is EpisodeAnalyticsOverlay c)
                c.SheetScroll.MaximumHeightRequest = (double)v;
        });

    public EpisodeAnalyticsOverlay()
    {
        InitializeComponent();
        EpStatsCloseButton.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() => CloseRequested?.Invoke(this, EventArgs.Empty))
        });
        EpStatsForumButton.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() => ForumRequested?.Invoke(this, EventArgs.Empty))
        });
    }

    public event EventHandler CloseRequested;

    public event EventHandler ForumRequested;

    public double SheetMaxWidth
    {
        get => (double)GetValue(SheetMaxWidthProperty);
        set => SetValue(SheetMaxWidthProperty, value);
    }

    public Thickness SheetPadding
    {
        get => (Thickness)GetValue(SheetPaddingProperty);
        set => SetValue(SheetPaddingProperty, value);
    }

    public double ScrollMaxHeight
    {
        get => (double)GetValue(ScrollMaxHeightProperty);
        set => SetValue(ScrollMaxHeightProperty, value);
    }

    // Element surface consumed by EpisodeAnalyticsController.
    public Label HeaderLabel => EpStatsHeaderLabel;
    public Label SubheaderLabel => EpStatsSubheaderLabel;
    public Label ScorePill => EpStatsScorePill;
    public Label RepliesPill => EpStatsRepliesPill;
    public Border RepliesBorder => EpStatsRepliesBorder;
    public Border VotesBorder => EpStatsVotesBorder;
    public Label VotesPill => EpStatsVotesPill;
    public Label VotesTitle => EpStatsVotesTitle;
    public View VotesSection => EpStatsVotesSection;
    public VerticalStackLayout VoteBars => EpStatsVoteBars;
    public View HistorySection => EpStatsHistorySection;
    public VerticalStackLayout HistoryRows => EpStatsHistoryRows;
    public View CharactersSection => EpStatsCharactersSection;
    public HorizontalStackLayout CharactersRow => EpStatsCharactersRow;
    public View StaffSection => EpStatsStaffSection;
    public VerticalStackLayout StaffRows => EpStatsStaffRows;
    public Label EmptyLabel => EpStatsEmptyLabel;
    public Label SynopsisLabel => EpStatsSynopsisLabel;
    public View ForumButton => EpStatsForumButton;
    public View LoadingRow => EpStatsLoadingRow;
}

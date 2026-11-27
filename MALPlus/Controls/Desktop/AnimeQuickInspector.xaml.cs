using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Converters;
using MALPlus.Models.Enums;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace MALPlus.Controls.Desktop;

/// <summary>
///     Right-hand quick-view and editing drawer (Option B1) shown when selecting a poster card on
///     Windows Desktop: Option 1 header/info/full-synopsis layout paired with Option 3's single-row
///     status/episodes/score bar and app-native visual chips.
/// </summary>
public partial class AnimeQuickInspector : ContentView
{
    public const double DrawerWidth = 372d;

    private static readonly StringToImageSourceConverter ImageConverter = new();

    private AnimeItemViewModel _item;
    private bool _isManga;
    private CancellationTokenSource _fetchCts;
    private string _trailerUrl;
    private string _loadedSeason;
    private string _loadedStatus;

    public AnimeItemViewModel CurrentItem => _item;

    public event EventHandler<AnimeItemViewModel> OpenDetailsRequested;
    public event EventHandler<AnimeItemViewModel> ShareRequested;
    public event EventHandler<AnimeItemViewModel> MoreOptionsRequested;
    public event EventHandler<string> TrailerRequested;
    public event EventHandler ClosedRequested;

    public AnimeQuickInspector()
    {
        InitializeComponent();
        CollapseDrawer();
    }

    public void CollapseDrawer()
    {
        _fetchCts?.Cancel();
        UnsubscribeItem();
        _item = null;
        _trailerUrl = null;
        _loadedSeason = null;
        _loadedStatus = null;
        IsVisible = false;
        WidthRequest = 0;
    }

    public void ShowItem(AnimeItemViewModel item, bool isManga)
    {
        if (item == null)
        {
            CollapseDrawer();
            return;
        }

#if !WINDOWS
        return;
#else
        if (!ReferenceEquals(_item, item))
        {
            UnsubscribeItem();
            _item = item;
            _item.PropertyChanged += OnItemPropertyChanged;
            _trailerUrl = null;
            _loadedSeason = null;
            _loadedStatus = null;
            StatusPickerStrip.IsVisible = false;
            ScorePickerStrip.IsVisible = false;
        }

        _isManga = isManga;
        WidthRequest = DrawerWidth;
        IsVisible = true;

        BindHeaderAndControls();
        _ = LoadSummaryPreviewAsync(item, !isManga);
#endif
    }

    private void UnsubscribeItem()
    {
        if (_item != null)
            _item.PropertyChanged -= OnItemPropertyChanged;
    }

    private void OnItemPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (_item == null)
            return;
        MainThread.BeginInvokeOnMainThread(BindHeaderAndControls);
    }

    private void BindHeaderAndControls()
    {
        if (_item == null)
            return;

        PosterThumb.Source = null;
        if (!string.IsNullOrWhiteSpace(_item.ImgUrl))
            PosterThumb.Source = ImageConverter.Convert(_item.ImgUrl, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;

        TitleLabel.Text = _item.Title ?? string.Empty;

        TypeChip.IsVisible = !string.IsNullOrWhiteSpace(_item.Type);
        TypeLabel.Text = _item.Type ?? string.Empty;

        var season = !string.IsNullOrWhiteSpace(_loadedSeason) ? _loadedSeason : _item.SeasonTag;
        SeasonChip.IsVisible = !string.IsNullOrWhiteSpace(season);
        SeasonLabel.Text = season ?? string.Empty;

        AirChip.IsVisible = !string.IsNullOrWhiteSpace(_item.TimeTillNextAirCache);
        AirLabel.Text = _item.TimeTillNextAirCache ?? string.Empty;

        ScoreChip.IsVisible = _item.GlobalScore > 0;
        ScoreGlobalLabel.Text = _item.GlobalScore > 0 ? $"★ {_item.GlobalScore:0.00}" : string.Empty;

        UpdateMetaSubline();

        LibraryCard.IsVisible = _item.Auth;
        AddCard.IsVisible = !_item.Auth;

        if (_item.Auth)
        {
            StatusButtonLabel.Text = $"{_item.MyStatusBind} ▾";
            ProgressValueLabel.Text = _item.MyEpisodesBindShort;
            MyScoreLabel.Text = _item.MyScore > 0 ? $"★ {_item.MyScore:0}" : "★ Rate";
        }
    }

    private void UpdateMetaSubline()
    {
        if (_item == null)
            return;

        var parts = new List<string>();
        if (_item.AllEpisodesFocused > 0)
            parts.Add(_isManga ? $"{_item.AllEpisodesFocused} Ch" : $"{_item.AllEpisodesFocused} Eps");
        if (!string.IsNullOrWhiteSpace(_loadedStatus))
            parts.Add(_loadedStatus);
        MetaLineLabel.Text = parts.Count > 0 ? string.Join(" • ", parts) : string.Empty;
    }

    private async Task LoadSummaryPreviewAsync(AnimeItemViewModel item, bool isAnime)
    {
        _fetchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _fetchCts = cts;

        SynopsisLabel.Text = "Loading synopsis…";
        SeriesInfoSection.IsVisible = false;
        TrailerPill.IsVisible = false;
        GenresSection.IsVisible = false;
        GenresWrap.Children.Clear();

        try
        {
            var data = await new AnimeGeneralDetailsQuery().GetAnimeDetails(false, item.Id.ToString(), item.Title, isAnime);
            if (cts.IsCancellationRequested || !ReferenceEquals(_item, item))
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!ReferenceEquals(_item, item))
                    return;

                _loadedSeason = data?.Season;
                _loadedStatus = data?.Status;
                _trailerUrl = isAnime ? data?.TrailerUrl : null;

                var season = !string.IsNullOrWhiteSpace(_loadedSeason) ? _loadedSeason : item.SeasonTag;
                SeasonChip.IsVisible = !string.IsNullOrWhiteSpace(season);
                SeasonLabel.Text = season ?? string.Empty;
                UpdateMetaSubline();

                if (data != null)
                {
                    TrailerPill.IsVisible = !string.IsNullOrWhiteSpace(_trailerUrl);

                    if (isAnime)
                    {
                        CreatorCaptionLabel.Text = "STUDIO";
                        var studios = data.Studios?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                        CreatorValueLabel.Text = studios != null && studios.Count > 0 ? string.Join(", ", studios) : "—";
                    }
                    else
                    {
                        CreatorCaptionLabel.Text = "AUTHOR";
                        var authors = data.Authors?.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
                        CreatorValueLabel.Text = authors != null && authors.Count > 0 ? string.Join(", ", authors) : "—";
                    }

                    SourceValueLabel.Text = isAnime
                        ? (!string.IsNullOrWhiteSpace(data.Source) ? data.Source : "—")
                        : (!string.IsNullOrWhiteSpace(data.Type) ? data.Type : "—");

                    var rankParts = new List<string>();
                    if (data.Rank > 0)
                        rankParts.Add($"#{data.Rank}");
                    if (data.Popularity > 0)
                        rankParts.Add($"Pop #{data.Popularity}");
                    RankValueLabel.Text = rankParts.Count > 0 ? string.Join(" · ", rankParts) : "—";

                    var isAiring = isAnime && !string.IsNullOrWhiteSpace(data.Status) &&
                                   data.Status.Contains("Airing", StringComparison.OrdinalIgnoreCase) &&
                                   !data.Status.Contains("Finished", StringComparison.OrdinalIgnoreCase);
                    if (isAiring && !string.IsNullOrWhiteSpace(data.Broadcast))
                    {
                        ScheduleCaptionLabel.Text = "BROADCAST";
                        ScheduleValueLabel.Text = data.Broadcast;
                    }
                    else if (isAnime)
                    {
                        ScheduleCaptionLabel.Text = "DURATION";
                        ScheduleValueLabel.Text = !string.IsNullOrWhiteSpace(data.Duration) ? data.Duration : "—";
                    }
                    else
                    {
                        ScheduleCaptionLabel.Text = "VOLUMES";
                        ScheduleValueLabel.Text = data.AllVolumes > 0 ? $"{data.AllVolumes} Vols" : "—";
                    }

                    SeriesInfoSection.IsVisible = true;
                }

                var synopsis = data?.Synopsis;
                SynopsisLabel.Text = string.IsNullOrWhiteSpace(synopsis)
                    ? "No synopsis cached yet. Open full details to load."
                    : synopsis.Trim();

                GenresWrap.Children.Clear();
                if (data?.Genres != null && data.Genres.Count > 0)
                {
                    foreach (var genre in data.Genres)
                    {
                        if (string.IsNullOrWhiteSpace(genre))
                            continue;
                        GenresWrap.Children.Add(new Border
                        {
                            BackgroundColor = Application.Current?.Resources["TabChipInactiveBg"] as Color ?? Color.FromArgb("#141D2B"),
                            Stroke = Application.Current?.Resources["EmBorderBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb("#1E3A52")),
                            StrokeThickness = 1,
                            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) },
                            Padding = new Thickness(9, 4),
                            Margin = new Thickness(0, 0, 6, 6),
                            Content = new Label
                            {
                                Text = genre,
                                FontFamily = "Inter",
                                FontSize = 11.5,
                                TextColor = Colors.White,
                                MaxLines = 1
                            }
                        });
                    }
                    GenresSection.IsVisible = GenresWrap.Children.Count > 0;
                }
            });
        }
        catch
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_item, item))
                return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                SynopsisLabel.Text = "Open full details to view full synopsis and metadata.";
            });
        }
    }

    private void OnCloseTapped(object sender, TappedEventArgs e)
    {
        CollapseDrawer();
        ClosedRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnIncrementClicked(object sender, EventArgs e)
    {
        if (_item?.IncrementWatchedCommand?.CanExecute(null) == true)
            _item.IncrementWatchedCommand.Execute(null);
    }

    private void OnDecrementClicked(object sender, EventArgs e)
    {
        if (_item?.DecrementWatchedCommand?.CanExecute(null) == true)
            _item.DecrementWatchedCommand.Execute(null);
    }

    private void OnStatusPillToggleTapped(object sender, TappedEventArgs e)
    {
        if (_item == null)
            return;
        ScorePickerStrip.IsVisible = false;
        if (!StatusPickerStrip.IsVisible)
            RebuildStatusPicker();
        StatusPickerStrip.IsVisible = !StatusPickerStrip.IsVisible;
    }

    private void RebuildStatusPicker()
    {
        StatusPickerStrip.Children.Clear();
        foreach (AnimeStatus status in Enum.GetValues(typeof(AnimeStatus)))
        {
            if (status == AnimeStatus.AllOrAiring)
                continue;
            var picked = status;
            var active = _item?.MyStatus == picked;
            var chip = new Border
            {
                BackgroundColor = active
                    ? Color.FromArgb("#0066FF")
                    : (Application.Current?.Resources["TabChipInactiveBg"] as Color ?? Color.FromArgb("#141D2B")),
                Stroke = Application.Current?.Resources["EmBorderBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb("#1E3A52")),
                StrokeThickness = active ? 0 : 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(7) },
                Padding = new Thickness(9, 5),
                Margin = new Thickness(0, 0, 5, 5),
                Content = new Label
                {
                    Text = MALPlus.XShared.Utils.Utilities.StatusToString((int)picked, _isManga),
                    FontFamily = "InterSemiBold",
                    FontSize = 11.5,
                    TextColor = Colors.White
                }
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                StatusPickerStrip.IsVisible = false;
                _item?.ChangeStatus(picked);
            };
            chip.GestureRecognizers.Add(tap);
            StatusPickerStrip.Children.Add(chip);
        }
    }

    private void OnScorePillToggleTapped(object sender, TappedEventArgs e)
    {
        if (_item == null)
            return;
        StatusPickerStrip.IsVisible = false;
        if (!ScorePickerStrip.IsVisible)
            RebuildScorePicker();
        ScorePickerStrip.IsVisible = !ScorePickerStrip.IsVisible;
    }

    private void RebuildScorePicker()
    {
        ScorePickerStrip.Children.Clear();
        for (int s = 10; s >= 0; s--)
        {
            var picked = s;
            var active = (int)_item.MyScore == picked;
            var chip = new Border
            {
                BackgroundColor = active
                    ? Color.FromArgb("#0066FF")
                    : (Application.Current?.Resources["TabChipInactiveBg"] as Color ?? Color.FromArgb("#141D2B")),
                Stroke = Application.Current?.Resources["EmBorderBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb("#1E3A52")),
                StrokeThickness = active ? 0 : 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) },
                Padding = new Thickness(8, 4),
                Margin = new Thickness(0, 0, 5, 5),
                Content = new Label
                {
                    Text = picked == 0 ? "Clear" : picked.ToString(),
                    FontFamily = "InterSemiBold",
                    FontSize = 11.5,
                    TextColor = Colors.White
                }
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                ScorePickerStrip.IsVisible = false;
                _item?.ChangeScore(picked.ToString());
            };
            chip.GestureRecognizers.Add(tap);
            ScorePickerStrip.Children.Add(chip);
        }
    }

    private void OnTrailerTapped(object sender, TappedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_trailerUrl))
            TrailerRequested?.Invoke(this, _trailerUrl);
    }

    private void OnShareTapped(object sender, TappedEventArgs e)
    {
        if (_item != null)
            ShareRequested?.Invoke(this, _item);
    }

    private void OnMoreOptionsTapped(object sender, TappedEventArgs e)
    {
        if (_item != null)
            MoreOptionsRequested?.Invoke(this, _item);
    }

    private void OnAddToListClicked(object sender, EventArgs e)
    {
        if (_item?.AddAnimeCommand?.CanExecute(null) == true)
            _item.AddAnimeCommand.Execute(null);
    }

    private void OnOpenInMalClicked(object sender, EventArgs e)
    {
        if (_item?.OpenInMALCommand?.CanExecute(null) == true)
            _item.OpenInMALCommand.Execute(null);
    }

    private void OnOpenDetailsClicked(object sender, EventArgs e)
    {
        if (_item != null)
            OpenDetailsRequested?.Invoke(this, _item);
    }
}

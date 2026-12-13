using MALPlus.Controls;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Comm.Anime;

namespace MALPlus.Services;

/// <summary>
///     The episode analytics sheet shared by the mobile and desktop details pages: owns
///     the overlay state, the history query and its cancellation, and the vote/history
///     row builders. Pages keep only their XAML subtree and resolve it through the
///     overlay root passed in here; the EpStats* element names are the contract.
/// </summary>
public sealed class EpisodeAnalyticsController
{
    private readonly View _overlay;
    private readonly Label _headerLabel;
    private readonly Label _subheaderLabel;
    private readonly Label _scorePill;
    private readonly Label _repliesPill;
    private readonly Border _repliesBorder;
    private readonly Border _votesBorder;
    private readonly Label _votesPill;
    private readonly Label _votesTitle;
    private readonly View _votesSection;
    private readonly VerticalStackLayout _voteBars;
    private readonly View _historySection;
    private readonly VerticalStackLayout _historyRows;
    private readonly View _charactersSection;
    private readonly HorizontalStackLayout _charactersRow;
    private readonly View _staffSection;
    private readonly VerticalStackLayout _staffRows;
    private readonly Label _emptyLabel;
    private readonly Label _synopsisLabel;
    private readonly View _forumButton;
    private readonly View _loadingRow;
    private readonly AnimeEpisodesQuery _query = new();
    private CancellationTokenSource _cts;
    private AnimeEpisode _episode;

    public EpisodeAnalyticsController(View overlay, EpisodeAnalyticsOverlay sheet)
    {
        _overlay = overlay;
        _headerLabel = sheet.HeaderLabel;
        _subheaderLabel = sheet.SubheaderLabel;
        _scorePill = sheet.ScorePill;
        _repliesPill = sheet.RepliesPill;
        _repliesBorder = sheet.RepliesBorder;
        _votesBorder = sheet.VotesBorder;
        _votesPill = sheet.VotesPill;
        _votesTitle = sheet.VotesTitle;
        _votesSection = sheet.VotesSection;
        _voteBars = sheet.VoteBars;
        _historySection = sheet.HistorySection;
        _historyRows = sheet.HistoryRows;
        _charactersSection = sheet.CharactersSection;
        _charactersRow = sheet.CharactersRow;
        _staffSection = sheet.StaffSection;
        _staffRows = sheet.StaffRows;
        _emptyLabel = sheet.EmptyLabel;
        _synopsisLabel = sheet.SynopsisLabel;
        _forumButton = sheet.ForumButton;
        _loadingRow = sheet.LoadingRow;
        sheet.CloseRequested += (_, _) => Close();
        sheet.ForumRequested += async (_, _) => await CloseAndOpenForumAsync();
    }

    public void Close()
    {
        _cts?.Cancel();
        _overlay.IsVisible = false;
    }

    public async Task CloseAndOpenForumAsync()
    {
        var ep = _episode;
        _overlay.IsVisible = false;
        await OpenForumAsync(ep);
    }

    public async Task OpenAsync(AnimeEpisode episode, int malId)
    {
        if (episode == null)
            return;

        _episode = episode;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _headerLabel.Text = $"Ep {episode.EpisodeId} · {episode.Title}";
        _subheaderLabel.Text = episode.HasAiredLabel ? $"Aired {episode.AiredLabel}" : "Episode analytics";
        _scorePill.Text = episode.HasScore
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {episode.Score.Value:0.00} / 5")
            : "No score";

        if (episode.Replies.HasValue && episode.Replies.Value > 0)
        {
            _repliesPill.Text = $"{episode.Replies.Value:N0} replies";
            _repliesBorder.IsVisible = true;
        }
        else
        {
            _repliesBorder.IsVisible = false;
        }

        _votesBorder.IsVisible = false;
        _voteBars.Children.Clear();
        _historyRows.Children.Clear();
        _charactersRow.Children.Clear();
        _staffRows.Children.Clear();
        _votesSection.IsVisible = false;
        _historySection.IsVisible = false;
        _charactersSection.IsVisible = false;
        _staffSection.IsVisible = false;
        _emptyLabel.IsVisible = false;

        if (!string.IsNullOrWhiteSpace(episode.Synopsis))
        {
            _synopsisLabel.Text = episode.Synopsis;
            _synopsisLabel.IsVisible = true;
        }
        else
        {
            _synopsisLabel.IsVisible = false;
        }

        _forumButton.IsVisible = !string.IsNullOrWhiteSpace(episode.ForumUrl);
        _loadingRow.IsVisible = true;
        _overlay.IsVisible = true;

        try
        {
            var historyTask = _query.GetEpisodeHistoryAsync(malId, episode.EpisodeId, token);
            var creditsTask = _query.GetEpisodeCreditsAsync(malId, episode.EpisodeId, token);

            var history = await historyTask;
            if (token.IsCancellationRequested)
                return;

            _loadingRow.IsVisible = false;

            var hasHistory = history != null && history.Count > 0;
            if (hasHistory)
            {
                // Vote distribution from the most recent snapshot that includes votes
                var latestVotes = history.FirstOrDefault(h => h.Votes != null && h.Votes.Scores.Count > 0)?.Votes;
                if (latestVotes != null)
                {
                    _votesPill.Text = $"{latestVotes.Total:N0} votes";
                    _votesBorder.IsVisible = true;
                    _votesTitle.Text = $"Vote distribution ({latestVotes.Total:N0} votes)";
                    _votesSection.IsVisible = true;

                    foreach (var bucket in latestVotes.Scores.OrderByDescending(b => b.Score))
                    {
                        _voteBars.Children.Add(BuildVoteBarRow(bucket.Score, bucket.Votes, bucket.Percentage));
                    }
                }

                // Recent timeline snapshots
                var timeline = history.Take(8).ToList();
                if (timeline.Count > 0)
                {
                    _historySection.IsVisible = true;
                    foreach (var entry in timeline)
                    {
                        _historyRows.Children.Add(BuildHistoryRow(entry));
                    }
                }
            }

            var credits = await creditsTask;
            if (token.IsCancellationRequested)
                return;

            var hasCredits = credits != null && credits.HasAny;
            if (hasCredits)
            {
                if (credits.Characters.Count > 0)
                {
                    _charactersSection.IsVisible = true;
                    foreach (var ch in credits.Characters.Take(24))
                        _charactersRow.Children.Add(BuildCharacterCard(ch));
                }

                if (credits.Staff.Count > 0)
                {
                    _staffSection.IsVisible = true;
                    foreach (var st in credits.Staff.Take(20))
                        _staffRows.Children.Add(BuildStaffRow(st));
                }
            }

            if (!hasHistory && !hasCredits)
                _emptyLabel.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        catch
        {
            _loadingRow.IsVisible = false;
            _emptyLabel.IsVisible = true;
        }
    }

    public static async Task OpenForumAsync(AnimeEpisode episode)
    {
        try
        {
            if (episode == null || string.IsNullOrWhiteSpace(episode.ForumUrl))
                return;
            var match = System.Text.RegularExpressions.Regex.Match(
                episode.ForumUrl,
                @"(?:topicid|topic)=([0-9]+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success)
                return;
            await Shell.Current.GoToAsync($"forumtopic?id={match.Groups[1].Value}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("EpisodeAnalytics", "MALPLUS OpenEpisodeForumAsync failed: " + ex.GetType().Name);
        }
    }

    private static View BuildVoteBarRow(int stars, int votes, double percentage)
    {
        var barColor = stars switch
        {
            5 => Color.FromArgb("#2E9E5B"),
            4 => Color.FromArgb("#3B82F6"),
            3 => Color.FromArgb("#60A5FA"),
            2 => Color.FromArgb("#FFB84D"),
            _ => Color.FromArgb("#FF6666")
        };

        var pct = Math.Clamp(percentage, 0, 100);
        var track = new Grid
        {
            HeightRequest = 10,
            VerticalOptions = LayoutOptions.Center
        };
        track.Children.Add(new BoxView
        {
            Color = Color.FromArgb("#1AFFFFFF"),
            CornerRadius = 5
        });

        var fillGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(Math.Max(0.5, pct), GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(Math.Max(0.01, 100 - pct), GridUnitType.Star) }
            }
        };
        fillGrid.Add(new BoxView
        {
            Color = barColor,
            CornerRadius = 5
        }, 0, 0);
        track.Children.Add(fillGrid);

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(30) },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = new GridLength(96) }
            },
            ColumnSpacing = 8
        };

        row.Add(new Label
        {
            Text = $"{stars}★",
            FontFamily = "InterSemiBold",
            FontSize = 11,
            TextColor = Color.FromArgb("#D0FFFFFF"),
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);

        row.Add(track, 1, 0);

        row.Add(new Label
        {
            Text = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{pct:0.0}% ({votes:N0})"),
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#90FFFFFF"),
            HorizontalTextAlignment = TextAlignment.End,
            VerticalOptions = LayoutOptions.Center
        }, 2, 0);

        return row;
    }

    private static View BuildHistoryRow(AnimeEpisodeHistoryEntry entry)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 10
        };

        row.Add(new Label
        {
            Text = entry.Date ?? "—",
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#A0FFFFFF"),
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);

        row.Add(new Label
        {
            Text = entry.Score.HasValue
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {entry.Score.Value:0.00}")
                : "—",
            FontFamily = "InterSemiBold",
            FontSize = 11,
            TextColor = Color.FromArgb("#93C5FD"),
            VerticalOptions = LayoutOptions.Center
        }, 1, 0);

        row.Add(new Label
        {
            Text = entry.Replies.HasValue ? $"{entry.Replies.Value:N0} replies" : "—",
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#80FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.End,
            MinimumWidthRequest = 72
        }, 2, 0);

        return row;
    }

    private View BuildCharacterCard(EpisodeCharacterCredit ch)
    {
        var stack = new VerticalStackLayout
        {
            WidthRequest = 86,
            Spacing = 4
        };

        if (ch.MalId > 0)
        {
            stack.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await NavigateFromSheetAsync($"character?id={ch.MalId}"))
            });
        }

        var avatarBorder = new Border
        {
            WidthRequest = 86,
            HeightRequest = 108,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            Stroke = Color.FromArgb("#26FFFFFF"),
            StrokeThickness = 1,
            BackgroundColor = Color.FromArgb("#14FFFFFF"),
            Padding = 0
        };

        if (!string.IsNullOrEmpty(ch.ImageUrl))
        {
            avatarBorder.Content = new Image
            {
                Source = ImageSource.FromUri(new Uri(ch.ImageUrl)),
                Aspect = Aspect.AspectFill
            };
        }

        stack.Children.Add(avatarBorder);
        stack.Children.Add(new Label
        {
            Text = ch.Name,
            FontFamily = "InterSemiBold",
            FontSize = 11,
            TextColor = Colors.White,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation
        });

        var sub = !string.IsNullOrEmpty(ch.VoiceActorName) ? ch.VoiceActorName : ch.Role;
        if (!string.IsNullOrEmpty(sub))
        {
            stack.Children.Add(new Label
            {
                Text = sub,
                FontFamily = "Inter",
                FontSize = 10,
                TextColor = Color.FromArgb("#80FFFFFF"),
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation
            });
        }

        return stack;
    }

    private View BuildStaffRow(EpisodeStaffCredit st)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 10,
            Padding = new Thickness(0, 3)
        };

        if (st.MalId > 0)
        {
            row.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await NavigateFromSheetAsync($"staff?id={st.MalId}"))
            });
        }

        row.Add(new Label
        {
            Text = st.Name,
            FontFamily = "InterMedium",
            FontSize = 11,
            TextColor = Colors.White,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);

        row.Add(new Label
        {
            Text = st.PositionsSummary,
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#93C5FD"),
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
            HorizontalTextAlignment = TextAlignment.End,
            VerticalOptions = LayoutOptions.Center
        }, 1, 0);

        return row;
    }

    private async Task NavigateFromSheetAsync(string route)
    {
        try
        {
            Close();
            await Shell.Current.GoToAsync(route);
        }
        catch (Exception ex)
        {
            AppLog.Warn("EpisodeAnalytics", "MALPLUS episode credit nav failed: " + ex.Message);
        }
    }
}

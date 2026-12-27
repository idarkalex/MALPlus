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
    private async void OnEpisodeTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode)
            return;
        if (episode.IsSpoilerHidden)
        {
            episode.SpoilerRevealed = true;
            return;
        }
        await EpisodeAnalyticsController.OpenForumAsync(episode);
    }


    private async void OnEpisodeStatsTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode || Vm == null)
            return;
        if (episode.IsSpoilerHidden)
        {
            episode.SpoilerRevealed = true;
            return;
        }
        await Analytics.OpenAsync(episode, Vm.Id);
    }

    private void OnEpisodeWatchedToggleTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode)
            return;
        Vm?.ToggleEpisodeWatched(episode);
    }

    private void OnCloseEpisodeAnalyticsTapped(object sender, TappedEventArgs e) => Analytics.Close();

    /// <summary>
    ///     Splits the recommendation blurb so it really wraps around the poster: the first slice sits
    ///     beside the artwork, whatever is left flows underneath it at full card width. The only honest
    ///     budget comes from the measured title height, so this runs on SizeChanged and memoizes its
    ///     inputs on the item.
    /// </summary>
    private void OnRecommendationTitleSized(object sender, EventArgs e)
    {
        if (sender is not Label title || title.BindingContext is not DirectRecommendationData item)
            return;

        var width = title.Width;
        var titleHeight = title.Height;
        if (width <= 1 || titleHeight <= 0)
            return;

        var unchanged = Math.Abs(item.SplitWidth - width) < 1 &&
                        Math.Abs(item.SplitTitleHeight - titleHeight) < 1 &&
                        string.Equals(item.DescriptionSplitSource, item.Description, StringComparison.Ordinal);
        if (unchanged)
            return;

        item.SplitWidth = width;
        item.SplitTitleHeight = titleHeight;

        var full = item.Description;
        if (string.IsNullOrWhiteSpace(full))
        {
            item.SetDescriptionSplit(null, null);
            return;
        }

        const double lineHeight = 13 * 1.35;
        const double rowSpacing = 8;
        const double charWidth = 7.2;
        const double posterHeight = 195;

        var available = Math.Max(0, posterHeight - titleHeight - rowSpacing);
        var lines = (int)Math.Floor(available / lineHeight);
        var charsPerLine = (int)Math.Floor(width / charWidth);
        var budget = charsPerLine * Math.Max(0, lines);
        if (budget <= 8)
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(null, full);
            return;
        }

        // If the full text fits or only exceeds by ~1 line, keep it all beside the poster
        // to avoid awkward orphan line breaks under the card.
        if (full.Length <= budget + 45)
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(full, null);
            return;
        }

        // Natural split: prioritize paragraph breaks (\n) and sentence endings (. ! ?)
        // so bullet points and sentences never break in half.
        int cut = -1;
        var minSearch = (int)(budget * 0.55);
        var maxSearch = Math.Min(full.Length - 1, budget);

        if (maxSearch > minSearch)
        {
            // 1. Newline / paragraph break
            var lastNewline = full.LastIndexOf('\n', maxSearch, maxSearch - minSearch);
            if (lastNewline > minSearch)
            {
                cut = lastNewline;
            }
            else
            {
                // 2. Sentence boundary (. ! ?)
                var lastDot = full.LastIndexOf(". ", maxSearch, maxSearch - minSearch);
                var lastExcl = full.LastIndexOf("! ", maxSearch, maxSearch - minSearch);
                var lastQ = full.LastIndexOf("? ", maxSearch, maxSearch - minSearch);
                var bestPunct = Math.Max(lastDot, Math.Max(lastExcl, lastQ));
                if (bestPunct > (int)(budget * 0.65))
                {
                    cut = bestPunct + 1;
                }
            }
        }

        // 3. Fallback: word boundary before budget
        if (cut <= 0)
        {
            cut = full.LastIndexOf(' ', maxSearch, maxSearch);
            if (cut <= 0)
                cut = maxSearch;
        }

        var top = full.Substring(0, cut).Trim();
        var bottom = full.Substring(cut).Trim();

        // Avoid leaving a tiny orphan word (< 4 chars) dangling at the end of DescriptionTop
        var lastSpace = top.LastIndexOf(' ');
        if (lastSpace > 0 && (top.Length - lastSpace - 1) < 4 && lastSpace > (budget * 0.65))
        {
            bottom = top.Substring(lastSpace + 1) + " " + bottom;
            top = top.Substring(0, lastSpace).TrimEnd();
        }

        // Avoid leaving a tiny orphan word (< 4 chars) as the first word of DescriptionBottom before a newline
        var firstNewlineInBottom = bottom.IndexOf('\n');
        if (firstNewlineInBottom > 0 && firstNewlineInBottom < 5)
        {
            top = top + " " + bottom.Substring(0, firstNewlineInBottom).Trim();
            bottom = bottom.Substring(firstNewlineInBottom + 1).TrimStart();
        }

        if (string.IsNullOrWhiteSpace(bottom))
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(top, null);
        }
        else
        {
            item.MinTopHeight = available;
            item.SetDescriptionSplit(top, bottom);
        }
    }


    private async void OnRecommendationTapped(object sender, TappedEventArgs e)
        => await NavigateToRelatedItem(e.Parameter as IDetailsPageArgs);

    private async void OnRelatedCardTapped(object sender, TappedEventArgs e)
    {
        var item = (sender as VisualElement)?.BindingContext as IDetailsPageArgs;
        if (item != null)
            await NavigateToRelatedItem(item);
    }

    private async void OnOpenInterestStacksTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (Vm == null || Vm.MalId <= 0)
                return;
            await Shell.Current.Navigation.PushAsync(new InterestStacksPage(Vm.MalId, Vm.AnimeMode, Vm.Title));
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnOpenInterestStacksTapped failed: " + ex.Message);
        }
    }

    private async Task NavigateToRelatedItem(IDetailsPageArgs item)
    {
        try
        {
            if (item == null || item.Id <= 0)
                return;
            var animeMode = item.Type != RelatedItemType.Manga;
            var args = new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, null, null)
            {
                AnimeMode = animeMode,
                Source = PageIndex.PageAnimeDetails,
                SourceTabIndex = Vm.DetailsPivotSelectedIndex
            };
            MauiDetailsNavigationHandoff.Set(args);
            var title = Uri.EscapeDataString(item.Title ?? string.Empty);
            var route = animeMode
                ? $"animedetails?id={item.Id}&title={title}"
                : $"animedetails?id={item.Id}&title={title}&manga=true";
            await Shell.Current.GoToAsync(route);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnRecommendationTapped failed: " + ex.GetType().Name);
        }
    }

    private void OnReviewMoreClicked(object sender, EventArgs e)
    {
        try
        {
            // CommandParameter carries the review instance when tapped from Button,
            // or BindingContext carries it when tapped from the Review Label.
            var review = (sender as Button)?.CommandParameter as AnimeReviewData
                         ?? (sender as Element)?.BindingContext as AnimeReviewData;
            if (review != null && review.ReviewToggleVisible)
                review.IsExpanded = !review.IsExpanded;
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnReviewMoreClicked failed: " + ex.GetType().Name);
        }
    }

    private async void OnStatusClicked(object sender, EventArgs e)
    {
        try
        {
            // Remember where the hero was: the status change re-lays-out the content and the
            // ScrollView clamps ScrollY (often to 0) before this handler runs, so use the cached
            // pre-press position instead of the (already lost) PageScroll.ScrollY.
            var heroScrollY = Math.Clamp(_lastHeroScrollY, 0, Math.Max(0, HeroCollapseRange));

            var options = new[]
            {
                AnimeStatus.Watching, AnimeStatus.Completed, AnimeStatus.OnHold,
                AnimeStatus.Dropped, AnimeStatus.PlanToWatch
            };
            var rows = options.Select(status => new OptionsSheetItem(
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false),
                "icon_status")).ToList();

            // Removal lives here rather than only in the overflow because this is the one control that
            // already says where the entry stands. Offered only while there is something to remove:
            // AddAnimeVisibility is the flag for "not on the list", so the row is added when it is
            // down, and an entry that was never added has nothing to take off.
            if (!Vm.AddAnimeVisibility)
                rows.Add(new OptionsSheetItem("Remove from list", "icon_list",
                    // action, not command: Choose runs a row's Command and then reports the row as
                    // chosen, so a row carrying the command AND being dispatched by label here ran the
                    // removal twice and the confirmation came back up a second time. Action is checked
                    // first and is the only one, so this row does exactly one thing.
                    action: () => Vm.RemoveAnimeCommand?.Execute(null),
                    destructive: true));

            var choice = await OptionsSheetHost.PickAsync("Set status", null, rows);
            if (string.IsNullOrEmpty(choice))
            {
                RestoreHeroScroll(heroScrollY);
                return;
            }

            var index = Array.IndexOf(options.Select(status =>
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false)).ToArray(), choice);
            if (index < 0)
            {
                RestoreHeroScroll(heroScrollY);
                return;
            }

            // Off the list there is no entry behind ChangeStatus, which writes straight onto the
            // library item. Setting a status is a decision to start following the entry, so it is put
            // on the list first, exactly as the stepper's plus does, and only then given that status.
            if (Vm.AddAnimeVisibility)
            {
                // Awaited, which is the whole point. AddAnimeCommand is async void: checked without
                // waiting, this raced the add and ChangeStatus lost, because the add finishes by
                // sending its own update with Settings.DefaultStatusAfterAdding, which is Plan to
                // watch. Choosing "On hold" from an entry that was not on the list landed on Plan to
                // watch every time for that reason and nothing else.
                if (!await Vm.AddToListAsync(options[index]))
                {
                    RestoreHeroScroll(heroScrollY);
                    return;
                }
            }

            if (options[index] == AnimeStatus.Completed && Vm.IsRewatching)
            {
                await Vm.CompleteRewatchAsync();
                RestoreHeroScroll(heroScrollY);
                return;
            }

            Vm.ChangeStatus(options[index]);
            // The sheet closing and status mutation both re-lay-out the content and can clamp
            // ScrollY, so restore the hero's pre-press position after the mutation runs.
            RestoreHeroScroll(heroScrollY);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnStatusClicked failed: " + ex.GetType().Name);
        }
    }

    private async void OnScoreClicked(object sender, EventArgs e)
    {
        try
        {
            // Remember where the hero was before the score change re-lays-out the content (use the
            // cached pre-press position; PageScroll.ScrollY is already clamped by the time we run).
            var heroScrollY = Math.Clamp(_lastHeroScrollY, 0, Math.Max(0, HeroCollapseRange));

            var rows = Enumerable.Range(0, 11)
                .Select(score => new OptionsSheetItem(score == 0 ? "0 (clear)" : score.ToString(), "icon_score"))
                .Reverse()
                .ToArray();
            var choice = await OptionsSheetHost.PickAsync("Set score", null, rows);
            // The sheet opening re-lays-out the content and clamps ScrollY to 0, so restore the
            // hero's position on the way out (even on cancel) from the cached pre-press value.
            RestoreHeroScroll(heroScrollY);
            if (string.IsNullOrEmpty(choice))
                return;
            var number = choice.Split(' ')[0];
            if (int.TryParse(number, out var score))
                Vm.ChangeScoreCommand.Execute(score.ToString());
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnScoreClicked failed: " + ex.GetType().Name);
        }
    }


/// <summary>
    /// The old client let you type the watched count straight into the flyout; the model still
    /// carries WatchedEpsInput and ChangeWatchedEps for it, only the input surface was missing.
    /// </summary>
    private async void OnEpisodesCounterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null)
                return;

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

            // An empty field clears the count, which is what the prompt says it does, so it is read as
            // zero rather than ignored. Anything that is not a number is ignored instead of being pushed
            // at the model, which used to be the only thing that could come back.
            vm.WatchedEpsInput = int.TryParse(entered.Trim(), out var watched) ? watched.ToString() : "0";
            vm.ChangeWatchedCommand.Execute(null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPlus OnEpisodesCounterTapped failed: " + ex.GetType().Name);
        }
    }

    private void OnTrailerClicked(object sender, EventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(Vm.TrailerUrl))
                return;
            ShowVideoOverlay(Vm.TrailerUrl);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnTrailerClicked failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     The synopsis is capped at four lines with a Show more underneath. Same reason as the
    ///     moreinfo note: the full text is printed by nobody on purpose, it just pushes the rest of
    ///     the tab below a wall of MAL Rewrite prose.
    /// </summary>
    private void OnSynopsisTapped(object sender, TappedEventArgs e)
    {
        Vm?.SetSynopsisExpanded();
    }

    /// <summary>
    ///     Expands the moreinfo note in place. The preview is capped at two lines because Tenrai's
    ///     field is AniDB's note dump: on a long show it is pages of crossover trivia and schedule
    ///     history that nobody wants pushed in front of them unasked.
    /// </summary>
    private void OnMoreInfoTapped(object sender, TappedEventArgs e)
    {
        Vm?.SetMoreInfoExpanded();
    }

    /// <summary>
    ///     An off-site reference chip. MAL is a list, not a browser, so these leave the app rather
    ///     than try to render inside it.
    /// </summary>
    private async void OnExternalLinkTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not string url || string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(url);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnExternalLinkTapped failed: " + ex.GetType().Name);
        }
    }

    private async void OnOpEdTapped(object sender, TappedEventArgs e)
        => await ResolveOpEdAsync(e.Parameter as string);

    /// <summary>
    ///     The row's own command, so the extracted rows share this handler with the rows that used to
    ///     own it themselves.
    /// </summary>
    /// <remarks>
    ///     Held in a field rather than built on each read: an inline RelayCommand leaves the delegate
    ///     with nothing rooting it and Execute becomes a silent no-op that still answers CanExecute
    ///     true, which is a row that highlights and does nothing.
    /// </remarks>
    public ICommand OpEdRowCommand => _opEdRowCommand ?? (_opEdRowCommand =
        new Command<string>(async text => await ResolveOpEdAsync(text)));

    private ICommand _opEdRowCommand;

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
            _player.HideFallbackNotice();
            _player.ShowLoading();

            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={entryId} reason={resolution.Reason}");
                _player.Stop();
                await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                _player.Play(resolution.Url, (failed, reason) => _player.ResolveFallbackAsync(request, failed, reason));
                if (resolution.IsFallback)
                    _player.ShowFallbackNotice(resolution.Source);
                return;
            }

            _player.Stop();
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(
                new Uri("https://www.youtube.com/results?search_query=" +
                        System.Net.WebUtility.UrlEncode(query)));
        }
        catch (Exception ex)
        {
            _player.Stop();
            MALPlus.Services.AppLog.Warn("Themes", "ResolveOpEdAsync: " + ex.GetType().Name);
        }
    }
}

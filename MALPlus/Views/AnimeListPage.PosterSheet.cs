using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeListPage
{
    /// <summary>
    ///     Long press on a poster: a small floating card, no title, because on a grid the entry is
    ///     right there under it and naming it again was the biggest thing on the panel.
    ///     <para>
    ///     Set status, Set score and Priority open a second level rather than acting straight away.
    ///     They used to be dead rows, because they carried neither a command nor a submenu.
    ///     </para>
    /// </summary>
    private void OnGridItemLongPressed(object sender, object item)
    {
        try
        {
            if (item is not MALPlus.XShared.ViewModels.AnimeItemViewModel viewModel)
                return;

            var manga = _lastMode == (int)AnimeListWorkModes.Manga;
            var rows = new List<MALPlus.Controls.OptionsSheetItem>
            {
                new("Share", "icon_share",
                    submenu: sheet => OpenPosterShareSubmenu(sheet, viewModel, manga)),
                new("Open in browser", "icon_search", viewModel.OpenInMALCommand)
            };

            // Only for an entry on the list, same as the original: a status or a score on something
            // that is not in the list has nothing to write to.
            if (viewModel.Auth)
            {
                rows.Add(BuildStatusSubmenu(viewModel, manga));
                rows.Add(BuildScoreSubmenu(viewModel));
                rows.Add(BuildPrioritySubmenu(viewModel));
                rows.Add(BuildWatchedSubmenu(viewModel, manga));
                rows.Add(new("Tags", "icon_tag", action: () => EditTags(viewModel),
                    value: string.IsNullOrWhiteSpace(viewModel.Notes) ? null : "✓"));
                rows.Add(new("Note", "icon_note", action: () => EditNote(viewModel),
                    value: string.IsNullOrWhiteSpace(viewModel.Comment) ? null : "✓"));
            }

            _sheetTarget = viewModel;
            PosterSheet.OpenCompact(rows);
            MainActivity.ArmMenuBackCallback(() => PosterSheet.Dismiss());
            global::Android.Util.Log.Info("MALPlus",
                $"MALPLUS poster menu opened for {viewModel.Id} '{viewModel.Title}' auth={viewModel.Auth} rows={rows.Count}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS poster options failed: " + ex.Message);
        }
    }

    private MALPlus.XShared.ViewModels.AnimeItemViewModel _sheetTarget;

    private List<MALPlus.Controls.OptionsSheetItem> BuildPosterShareRows(
        MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm,
        bool manga)
    {
        var isAnime = !manga;
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Recommend to friends", "icon_share", action: async () =>
            {
                var msg = ResourceLocator.ShareManager.GenerateRecommendMessage(
                    vm.Title, vm.Id, isAnime, vm.GlobalScore, vm.Type, vm.AllEpisodes);
                var url = $"https://myanimelist.net/{(isAnime ? "anime" : "manga")}/{vm.Id}";
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = isAnime,
                    ImageUrl = XShared.Utils.MalImageUrl.Normalize(vm.ImgUrl),
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = vm.SeasonTag,
                    TotalEpisodes = vm.AllEpisodes,
                    StatusText = "Recommended",
                    ShareText = msg,
                    Url = url
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            })
        };

        if (vm.Auth)
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Share my progress", "icon_user", action: async () =>
            {
                var isVolumes = !isAnime && XShared.Utils.Settings.MangaFocusVolumes;
                var watched = vm.MyEpisodesFocused;
                var total = vm.AllEpisodesFocused;
                var statusText = vm.IsRewatching
                    ? (isAnime ? "Rewatching" : "Rereading")
                    : vm.MyStatus.ToString();
                var msg = ResourceLocator.ShareManager.GenerateMyEntryMessage(
                    vm.Title, vm.Id, isAnime, statusText, (int)vm.MyScore, watched, total);
                var url = $"https://myanimelist.net/{(isAnime ? "anime" : "manga")}/{vm.Id}";
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = isAnime,
                    IsVolumes = isVolumes,
                    ImageUrl = XShared.Utils.MalImageUrl.Normalize(vm.ImgUrl),
                    Score = (int)vm.MyScore,
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = vm.SeasonTag,
                    WatchedEpisodes = watched,
                    TotalEpisodes = total,
                    RewatchCount = vm.RewatchingCount,
                    StatusText = statusText,
                    ProgressText = total > 0 ? $"{watched}/{total}" : $"{watched} {(isAnime ? "eps" : (isVolumes ? "vol" : "ch"))}",
                    ShareText = msg,
                    Url = url
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            }));
        }

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Share link only", "icon_list", action: () =>
        {
            var url = $"https://myanimelist.net/{(isAnime ? "anime" : "manga")}/{vm.Id}";
            var shareUrl = XShared.BL.ShareManager.FormatShareUrls(url);
            AppServices.Get<MALPlus.Adapters.IShareProvider>()?.Share(shareUrl);
        }));

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy link to clipboard", "icon_copy",
            vm.CopyLinkToClipboardCommand));
        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy title to clipboard", "icon_copy",
            vm.CopyTitleToClipboardCommand));

        return rows;
    }

    private bool OpenPosterShareSubmenu(
        MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm,
        bool manga)
    {
        try
        {
            var rows = BuildPosterShareRows(sheet, vm, manga);
            sheet.OpenSubmenu("Share", rows, () => ReopenPosterSheet(sheet));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS OpenPosterShareSubmenu failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    ///     The status list, with the entry's own status marked.
    ///     <para>
    ///     Reopened in place rather than as a second sheet, so Back inside the panel goes back a level
    ///     instead of closing it. The mark matters: without it there is nothing on screen to tell
    ///     whether the change landed, and an update that fails reverts itself silently.
    ///     </para>
    /// </summary>
    private MALPlus.Controls.OptionsSheetItem BuildStatusSubmenu(
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm, bool manga)
    {
        var options = new List<MALPlus.Controls.OptionsSheetItem>();
        foreach (AnimeStatus status in System.Enum.GetValues(typeof(AnimeStatus)))
        {
            // AllOrAiring is a query filter, not something a list entry can be set to.
            if (status == AnimeStatus.AllOrAiring)
                continue;
            var picked = status;
            options.Add(new MALPlus.Controls.OptionsSheetItem(
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, manga),
                "icon_status",
                action: () =>
                {
                    global::Android.Util.Log.Info("MALPlus",
                        $"MALPLUS menu status -> {(int)status} for {vm.Id} (was {(int)vm.MyStatus})");
                    vm.ChangeStatus(status);
                },
                value: vm.MyStatus == status ? "Current" : null));
        }


        return new MALPlus.Controls.OptionsSheetItem("Set status", "icon_status",
            value: MALPlus.XShared.Utils.Utilities.StatusToString((int)vm.MyStatus, manga),
            submenu: sheet =>
            {
                sheet.OpenSubmenu("Status", options, () => ReopenPosterSheet(sheet));
                return true;
            });
    }

    private MALPlus.Controls.OptionsSheetItem BuildScoreSubmenu(
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm)
    {
        var options = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("None", "icon_score",
                action: () => vm.ChangeScore("0"),
                value: vm.MyScore == 0 ? "Current" : null)
        };
        for (var score = 10; score >= 1; score--)
        {
            var picked = score;
            options.Add(new MALPlus.Controls.OptionsSheetItem(picked.ToString(), "icon_score",
                // A string, not an int: ChangeScore casts with "score as string", and an int there
                // becomes a null cast, which Convert.ToInt32 turns into 0. The score silently became
                // "unranked" instead of the number that was tapped.
                action: () =>
                {
                    global::Android.Util.Log.Info("MALPlus",
                        $"MALPLUS menu score -> {picked} for {vm.Id} (was {vm.MyScore})");
                    vm.ChangeScore(picked.ToString());
                },
                value: vm.MyScore == picked ? "Current" : null));
        }

        return new MALPlus.Controls.OptionsSheetItem("Set score", "icon_score",
            value: vm.MyScore == 0 ? "Unranked" : vm.MyScore.ToString("0"),
            submenu: sheet =>
            {
                sheet.OpenSubmenu("Score", options, () => ReopenPosterSheet(sheet));
                return true;
            });
    }

    private MALPlus.Controls.OptionsSheetItem BuildPrioritySubmenu(
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm)
    {
        var options = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Low", "icon_priority",
                action: () => vm.ChangePriority(AnimePriority.Low),
                value: vm.Priority == AnimePriority.Low ? "Current" : null),
            new("Medium", "icon_priority",
                action: () => vm.ChangePriority(AnimePriority.Medium),
                value: vm.Priority == AnimePriority.Medium ? "Current" : null),
            new("High", "icon_priority",
                action: () => vm.ChangePriority(AnimePriority.High),
                value: vm.Priority == AnimePriority.High ? "Current" : null)
        };

        return new MALPlus.Controls.OptionsSheetItem("Priority", "icon_priority",
            value: vm.Priority.ToString(),
            submenu: sheet =>
            {
                sheet.OpenSubmenu("Priority", options, () => ReopenPosterSheet(sheet));
                return true;
            });
    }

    private MALPlus.Controls.OptionsSheetItem BuildWatchedSubmenu(
        MALPlus.XShared.ViewModels.AnimeItemViewModel vm, bool manga)
    {
        // Whatever this entry actually counts in. For a manga with volumes in focus, "chapters" is the
        // wrong word AND the wrong field, and the entry would have been written to the other one.
        var byVolumes = manga && Settings.MangaFocusVolumes;
        var current = vm.MyEpisodesFocused;
        var total = vm.AllEpisodesFocused;

        var options = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("None", "icon_episodes",
                action: () => SetWatched(vm, 0),
                value: current == 0 ? "Current" : null)
        };
        // Up to the entry's own length where it is known, so the list is not a wall of numbers that
        // cannot be chosen anyway.
        var highest = total > 0 ? Math.Min(total, 30) : 12;
        for (var count = 1; count <= highest; count++)
        {
            var picked = count;
            options.Add(new MALPlus.Controls.OptionsSheetItem(picked.ToString(), "icon_episodes",
                action: () => SetWatched(vm, picked),
                value: current == picked ? "Current" : null));
        }

        // "Set episodes", not "Set episodes watched": the row is 264dp wide and the longer label ran
        // into the value on the right. The submenu title carries the full wording if it is needed.
        return new MALPlus.Controls.OptionsSheetItem(
            byVolumes ? "Set volumes" : manga ? "Set chapters" : "Set episodes",
            "icon_episodes",
            value: $"{current}/{(total == 0 ? "?" : total.ToString())}",
            submenu: sheet =>
            {
                sheet.OpenSubmenu(
                    byVolumes ? "Volumes read" : manga ? "Chapters read" : "Episodes watched", options,
                    () => ReopenPosterSheet(sheet));
                return true;
            });
    }

    /// <summary>
    ///     Sets the progress through the input property the entry already owns, rather than writing the
    ///     abstraction directly: the update query reads the item, not the parent, so a direct write
    ///     would send the old number.
    /// </summary>
    private static void SetWatched(MALPlus.XShared.ViewModels.AnimeItemViewModel vm, int count)
    {
        global::Android.Util.Log.Info("MALPlus",
            $"MALPLUS menu watched -> {count} for {vm.Id} (was {vm.MyEpisodesFocused})");
        vm.WatchedEpsInput = count.ToString();
        vm.ChangeWatchedEps();
    }

    private void EditNote(MALPlus.XShared.ViewModels.AnimeItemViewModel vm)
    {
        try
        {
            if (PosterSheet == null || vm == null) return;
            PosterSheet.OpenPrompt("Note", null, vm.Comment, "Write a note...", 2000, true,
                value => _ = vm.ChangeCommentAsync(value), null, multiline: true);
            MainActivity.ArmMenuBackCallback(() => PosterSheet.Dismiss());
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS EditNote failed: " + ex.Message);
        }
    }

    private void EditTags(MALPlus.XShared.ViewModels.AnimeItemViewModel vm)
    {
        try
        {
            if (PosterSheet == null || vm == null) return;
            PosterSheet.OpenPrompt("Tags", "Separate them with commas", vm.Notes,
                "favorite, rewatching...", 200, true,
                value => _ = vm.ChangeTagsAsync(value), null, keyboard: Keyboard.Text);
            MainActivity.ArmMenuBackCallback(() => PosterSheet.Dismiss());
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS EditTags failed: " + ex.Message);
        }
    }

    /// <summary>Rebuilds the first level, so Back out of a submenu lands on the menu, not on nothing.</summary>
    private bool ReopenPosterSheet(MALPlus.Controls.OptionsSheet sheet)
    {
        var vm = _sheetTarget;
        if (vm == null)
        {
            sheet.Dismiss();
            return false;
        }
        OnGridItemLongPressed(this, vm);
        return true;
    }

    private void OnPosterSheetClosed(object sender, EventArgs e)
    {
        MainActivity.DisarmMenuBackCallback();
        // The sheet owned the back gesture while it was open and disarming it left nothing in its
        // place. On a subpanel the gesture has to go back to leaving the panel, or one dismissal
        // would leave the panel unable to be left at all.
        _panelBackArmed = false;
        UpdatePanelBackNavigation();
    }
}

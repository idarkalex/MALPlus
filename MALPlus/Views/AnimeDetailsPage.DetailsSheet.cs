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
    private void OnShareButtonTapped(object sender, EventArgs e)
    {
        var vm = Vm;
        if (vm == null || DetailsSheet == null)
            return;

        OpenShareSubmenu(DetailsSheet, vm);
    }

    private bool OpenShareSubmenu(MALPlus.Controls.OptionsSheet sheet, AnimeDetailsPageViewModel vm)
    {
        try
        {
            sheet.Open("Share", vm.Title, BuildShareRows(sheet, vm));
            MainActivity.ArmMenuBackCallback(() => sheet.Dismiss());
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OpenShareSubmenu failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    ///     Rows behind the share entry. A opens them from its share chip and B/C from the More
    ///     menu, so both entry points have to offer exactly the same list.
    /// </summary>
    private List<MALPlus.Controls.OptionsSheetItem> BuildShareRows(MALPlus.Controls.OptionsSheet sheet,
        AnimeDetailsPageViewModel vm)
    {
        var onList = !vm.AddAnimeVisibility;
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Recommend to friends", "icon_share", action: async () =>
            {
                var msg = ResourceLocator.ShareManager.GenerateRecommendMessage(
                    vm.Title, vm.Id, vm.AnimeMode, vm.GlobalScore, vm.Type, vm.AllEpisodes);
                var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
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
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            })
        };

        if (onList)
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Share my progress", "icon_user", action: async () =>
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
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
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
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            }));
        }

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Share link only", "icon_list", action: () =>
        {
            var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
            var shareUrl = XShared.BL.ShareManager.FormatShareUrls(url);
            AppServices.Get<MALPlus.Adapters.IShareProvider>()?.Share(shareUrl);
        }));

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy link to clipboard", "icon_copy",
            vm.CopyToClipboardCommand));
        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy title to clipboard", "icon_copy",
            vm.CopyTitleToClipboardCommand));
        return rows;
    }

    /// <summary>
    ///     Share as a submenu of the More sheet, so the back arrow returns to More instead of
    ///     dropping the whole sheet.
    /// </summary>
    private bool OpenShareMenuSubmenu(MALPlus.Controls.OptionsSheet sheet, AnimeDetailsPageViewModel vm)
    {
        try
        {
            sheet.OpenSubmenu("Share", BuildShareRows(sheet, vm), () => OnShowMoreRequested());
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OpenShareMenuSubmenu failed: " + ex.Message);
            return false;
        }
    }

    private bool OpenPromotionalVideosSubmenu(MALPlus.Controls.OptionsSheet sheet,
        AnimeDetailsPageViewModel vm)
    {
        if (sheet == null || vm == null)
            return false;

        if (vm.AvailableVideos.Count > 0)
        {
            var rows = BuildPromotionalVideoRows(vm);
            sheet.OpenSubmenu("Promotional videos", rows, () => OnShowMoreRequested());
            return true;
        }

        var loadingRows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Loading promotional videos...", "icon_video", action: null)
        };
        sheet.OpenSubmenu("Promotional videos", loadingRows, () => OnShowMoreRequested());

        _ = Task.Run(async () =>
        {
            var videos = await vm.GetPromotionalVideosAsync();
            Dispatcher.Dispatch(() =>
            {
                if (!sheet.IsOpen)
                    return;
                var loadedRows = BuildPromotionalVideoRows(vm);
                sheet.OpenSubmenu("Promotional videos", loadedRows, () => OnShowMoreRequested());
            });
        });

        return true;
    }

    private List<MALPlus.Controls.OptionsSheetItem> BuildPromotionalVideoRows(AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>();

        if (!string.IsNullOrWhiteSpace(vm.TrailerUrl))
        {
            var trailerThumb = GetYouTubeThumbnail(vm.TrailerUrl);
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Main Trailer", "icon_video",
                action: () =>
                {
                    DetailsSheet?.Dismiss();
                    ShowVideoOverlay(vm.TrailerUrl);
                },
                previewUrl: trailerThumb));
        }

        foreach (var v in vm.AvailableVideos)
        {
            if (string.IsNullOrWhiteSpace(v.YtLink))
                continue;

            if (!string.IsNullOrWhiteSpace(vm.TrailerUrl) && string.Equals(v.YtLink, vm.TrailerUrl, StringComparison.OrdinalIgnoreCase))
                continue;

            var link = v.YtLink;
            var name = !string.IsNullOrWhiteSpace(v.Name) ? v.Name : "Promotional Video";
            var thumb = !string.IsNullOrWhiteSpace(v.Thumb) ? v.Thumb : GetYouTubeThumbnail(link);
            rows.Add(new MALPlus.Controls.OptionsSheetItem(name, "icon_video",
                action: () =>
                {
                    DetailsSheet?.Dismiss();
                    ShowVideoOverlay(link);
                },
                previewUrl: thumb));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("No promotional videos found", "icon_video", action: null));
        }

        return rows;
    }

    private static string GetYouTubeThumbnail(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var ytId = ExtractYouTubeId(url);
        return !string.IsNullOrWhiteSpace(ytId)
            ? $"https://img.youtube.com/vi/{ytId}/mqdefault.jpg"
            : null;
    }

    private static string ExtractYouTubeId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(url, @"(?:youtu\.be\/|v\/|u\/\w\/|embed\/|watch\?v=|\&v=)([^#\&\?]{11})");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    ///     The free text note, edited on the panel that is already up rather than in a dialog on top
    ///     of it.
    /// </summary>
    private void EditNote(AnimeDetailsPageViewModel vm)
    {
        try
        {
            if (DetailsSheet == null)
                return;

            DetailsSheet.OpenPrompt("Note", null, vm.Comment, "Write a note...", 2000, false,
                value => _ = vm.ChangeCommentAsync(value), null, multiline: true);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS EditNote failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     The tags, as the comma joined field MAL actually stores. Same shape as the note, one line.
    /// </summary>
    private void EditTags(AnimeDetailsPageViewModel vm)
    {
        try
        {
            if (DetailsSheet == null)
                return;

            DetailsSheet.OpenPrompt("Tags", "Separate them with commas", vm.TagsText,
                "favorite, rewatching...", 200, false,
                value => _ = vm.ChangeTagsAsync(value), null,
                keyboard: Keyboard.Text);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS EditTags failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Rewatch count, 1 to 5 plus none, which is the range the original offered. A submenu rather
    ///     than a picker dialog because it belongs to the panel the user is already in, and a dialog on
    ///     top of a sheet is two dismissible surfaces stacked.
    /// </summary>
    /// <summary>
    ///     This entry's own discussion board.
    ///     <para>
    ///     Straight to the route rather than through <c>NavigateForumBoardCommand</c>: that command goes
    ///     out to the platform's PageForumIndex, which in MAUI is the global forum index with no id, so
    ///     it opened the boards list instead of the entry's board.
    ///     </para>
    /// </summary>
    private static async void OpenForumBoard(
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        try
        {
            var title = Uri.EscapeDataString(vm.Title ?? "");
            var manga = vm.AnimeMode ? "0" : "1";
            await Shell.Current.GoToAsync($"forumboard?anime={vm.Id}&title={title}&manga={manga}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS forum board navigation failed: " + ex.Message);
        }
    }

    private bool OpenRewatchSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var currentCount = vm.RewatchCount;
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("None", "icon_episodes",
                action: () =>
                {
                    vm.SetRewatchCount(0);
                    sheet.Dismiss();
                },
                value: currentCount == 0 ? "✓" : null)
        };
        for (var count = 1; count <= 5; count++)
        {
            var picked = count;
            rows.Add(new MALPlus.Controls.OptionsSheetItem(picked.ToString(), "icon_episodes",
                action: () =>
                {
                    if (!vm.IsRewatching)
                    {
                        sheet.OpenConfirm(
                            vm.AnimeMode ? "Start rewatching?" : "Start rereading?",
                            vm.AnimeMode
                                ? $"Set rewatch count to {picked} and start rewatching (episodes reset to 0).\n\nDo you want to set your start date to today and clear the finish date?"
                                : $"Set reread count to {picked} and start rereading (chapters reset to 0).\n\nDo you want to set your start reading date to today and clear the finish reading date?",
                            "Update dates",
                            "Keep original dates",
                            destructive: false,
                            onConfirm: async () =>
                            {
                                await vm.SetRewatchCountAsync(picked);
                                await vm.StartRewatchingAsync(updateDates: true);
                            },
                            onCancel: async () =>
                            {
                                await vm.SetRewatchCountAsync(picked);
                                await vm.StartRewatchingAsync(updateDates: false);
                            });
                    }
                    else
                    {
                        vm.SetRewatchCount(picked);
                        sheet.Dismiss();
                    }
                },
                value: currentCount == picked ? "✓" : null));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Rewatch count" : "Reread count", rows, () => OnShowMoreRequested());
        return true;
    }

    private bool OpenStartDateSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new($"Today ({DateTime.Now:yyyy-MM-dd})", "icon_history", action: () =>
            {
                vm.StartDateTimeOffset = DateTimeOffset.Now;
                sheet.Dismiss();
            }),
            new("Custom date (YYYY-MM-DD)", "icon_history", action: () =>
            {
                sheet.OpenPrompt(vm.AnimeMode ? "Start date" : "Start reading date", "Enter date as YYYY-MM-DD",
                    vm.MyStartDate != "Not set" ? vm.MyStartDate : DateTime.Now.ToString("yyyy-MM-dd"),
                    "YYYY-MM-DD", 10, false,
                    value =>
                    {
                        if (DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dto))
                        {
                            vm.StartDateTimeOffset = dto;
                        }
                        else
                        {
                            MALPlus.XShared.ViewModels.ResourceLocator.SnackbarProvider.ShowText("Invalid date format. Use YYYY-MM-DD.");
                        }
                    },
                    onCancel: () => OnShowMoreRequested(),
                    keyboard: Keyboard.Numeric);
            })
        };

        if (vm.MyStartDate != "Not set")
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Clear date (Not set)", "icon_close",
                action: () =>
                {
                    vm.ResetStartDateCommand?.Execute(null);
                    sheet.Dismiss();
                },
                destructive: true));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Start date" : "Start reading date", rows, () => OnShowMoreRequested());
        return true;
    }

    private bool OpenEndDateSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new($"Today ({DateTime.Now:yyyy-MM-dd})", "icon_history", action: () =>
            {
                vm.EndDateTimeOffset = DateTimeOffset.Now;
                sheet.Dismiss();
            }),
            new("Custom date (YYYY-MM-DD)", "icon_history", action: () =>
            {
                sheet.OpenPrompt(vm.AnimeMode ? "Finish date" : "Finish reading date", "Enter date as YYYY-MM-DD",
                    vm.MyEndDate != "Not set" ? vm.MyEndDate : DateTime.Now.ToString("yyyy-MM-dd"),
                    "YYYY-MM-DD", 10, false,
                    value =>
                    {
                        if (DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dto))
                        {
                            vm.EndDateTimeOffset = dto;
                        }
                        else
                        {
                            MALPlus.XShared.ViewModels.ResourceLocator.SnackbarProvider.ShowText("Invalid date format. Use YYYY-MM-DD.");
                        }
                    },
                    onCancel: () => OnShowMoreRequested(),
                    keyboard: Keyboard.Numeric);
            })
        };

        if (vm.MyEndDate != "Not set")
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Clear date (Not set)", "icon_close",
                action: () =>
                {
                    vm.ResetEndDateCommand?.Execute(null);
                    sheet.Dismiss();
                },
                destructive: true));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Finish date" : "Finish reading date", rows, () => OnShowMoreRequested());
        return true;
    }

    private void OnDetailsSheetClosed(object sender, EventArgs e)
    {
        MainActivity.DisarmMenuBackCallback();
    }
}

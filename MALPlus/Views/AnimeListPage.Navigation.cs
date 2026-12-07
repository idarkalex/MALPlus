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
    private async void OnGridItemTapped(object sender, object item)
    {
        if (_navigatingToDetails || item is not AnimeItemViewModel viewModel)
            return;

#if WINDOWS
        if (QuickInspector != null &&
            (!QuickInspector.IsVisible || QuickInspector.CurrentItem?.Id != viewModel.Id))
        {
            QuickInspector.ShowItem(viewModel, IsCurrentModeManga());
            return;
        }
#endif
        await NavigateToDetailsAsync(viewModel);
    }

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is AnimeItemViewModel item)
            {
                AnimeGrid.Inner.SelectedItem = null;
                await NavigateToDetailsAsync(item);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS selection nav failed: " + ex.Message);
        }
    }

    private async Task NavigateToDetailsAsync(AnimeItemViewModel item)
    {
        if (_navigatingToDetails)
            return;
        _navigatingToDetails = true;
        try
        {
            var wm = (AnimeListWorkModes)_lastMode;
            var manga = wm == AnimeListWorkModes.Manga || wm == AnimeListWorkModes.TopManga || wm == AnimeListWorkModes.MangaAdapted;
            var titleQs = Uri.EscapeDataString(item.Title ?? string.Empty);
            var source = wm == AnimeListWorkModes.Manga
                ? PageIndex.PageMangaList
                : PageIndex.PageAnimeList;
            var detailsArgs = new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, item,
                BuildArgs(_lastMode, _lastStatus))
            {
                Source = source,
                AnimeMode = !manga
            };
            var route = manga
                ? $"animedetails?id={item.Id}&title={titleQs}&manga=true"
                : $"animedetails?id={item.Id}&title={titleQs}";

            // Declared rather than inferred. Coming back from this page is the one navigation that has
            // to reopen the panel it left, and it cannot be worked out afterwards: MAUI re-applies the
            // [QueryProperty] values when the shell pops, so by the time this page appears its Mode
            // holds whatever the shell last had, which for a panel opened off More is the plain
            // library's own value rather than the panel's. The log showed mode=1 going out and mode=0
            // coming back with _appliedMode still sitting on 1, so the fallback never got a look in.
            _returningFromDetails = true;
            _detailsReturnMode = _lastMode;
            _detailsReturnManga = manga;
            _detailsReturnStatus = _lastStatus >= 0 ? _lastStatus : _appliedStatus;

            _panelBackArmed = false;
            MainActivity.DisarmMenuBackCallback();
            AnimeGrid?.SetInteractionEnabled(false);
            if (QuickInspector != null)
                QuickInspector.InputTransparent = true;

            if (!await MauiDetailsNavigationHandoff.NavigateAsync(route, detailsArgs))
            {
                AnimeGrid?.SetInteractionEnabled(true);
                if (QuickInspector != null)
                    QuickInspector.InputTransparent = false;
            }
        }
        catch (Exception ex)
        {
            AnimeGrid?.SetInteractionEnabled(true);
            if (QuickInspector != null)
                QuickInspector.InputTransparent = false;
            AppLog.Warn("AnimeList", "MALPLUS selection nav failed: " + ex.Message);
        }
        finally
        {
            _navigatingToDetails = false;
        }
    }

    private int _detailsReturnMode = -1;
    private bool _detailsReturnManga;
    private int _detailsReturnStatus = -1;

    /// <summary>
    ///     The way back from a details page this list opened: straight to this list, in the state it was
    ///     showing.
    /// </summary>
    private void ReturnFromDetailsAsync()
    {
        MainActivity.DisarmMenuBackCallback();
        _detailsReturnMode = -1;
        _detailsReturnManga = false;
        _detailsReturnStatus = -1;
        _ = MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                var nav = Shell.Current?.Navigation;
                if (nav != null && nav.NavigationStack != null && nav.NavigationStack.Count > 1)
                {
                    await nav.PopAsync();
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimeList", "MALPLUS return from details failed: " + ex.GetType().Name);
            }
        });
    }
}

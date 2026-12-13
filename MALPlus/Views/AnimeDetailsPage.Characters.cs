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
    private void OnCharacterItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.Count == 0)
            return;
        var id = ResolveCharacterId(e.CurrentSelection[0]);
        ClearSenderSelection(sender);
        if (id > 0)
            _ = NavigateToCharacter(id);
    }

    // All three CollectionViews (CharactersList, MangaCharactersList, StaffList) are now
    // BindableLayouts to avoid WinUI 3 ItemsRepeater crashes with dynamic HeightRequest.
    // Taps are handled via TapGestureRecognizer in the templates instead of SelectionChanged.
    private void OnMangaCharacterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as MangaCharacterCard)
                       ?? (sender as BindableObject)?.BindingContext as MangaCharacterCard;
            var id = ResolveStringId(card?.Id);
            if (id > 0)
                _ = NavigateToCharacter(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnMangaCharacterTapped: " + ex.Message);
        }
    }

    // CharactersList (anime) is now a BindableLayout to avoid the same WinUI 3 crash.
    private void OnAnimeCharacterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as AnimeCharacterCard)
                       ?? (sender as BindableObject)?.BindingContext as AnimeCharacterCard;
            var id = ResolveStringId(card?.AnimeCharacter?.Data?.Id);
            if (id > 0)
                _ = NavigateToCharacter(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnAnimeCharacterTapped: " + ex.Message);
        }
    }

    // StaffList is now a FlexLayout+BindableLayout to avoid the same WinUI 3 crash.
    private void OnStaffItemTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as StaffCard)
                       ?? (sender as BindableObject)?.BindingContext as StaffCard;
            var id = ResolveStringId(card?.Id);
            if (id > 0)
                _ = NavigateToStaff(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnStaffItemTapped: " + ex.Message);
        }
    }

private async void OnJapaneseVoiceClicked(object sender, EventArgs e)
    {
        try
        {
            if (TryGetNavigationId((sender as ImageButton)?.CommandParameter, out var id))
                await Shell.Current.GoToAsync($"staff?id={id}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPlus OnJapaneseVoiceClicked failed: " + ex.Message);
        }
    }

    private async void OnJapaneseVoiceTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (TryGetNavigationId(e?.Parameter, out var id))
                await Shell.Current.GoToAsync($"staff?id={id}");
            else if (sender is BindableObject bo && bo.BindingContext is AnimeCharacterCard card &&
                     TryGetNavigationId(card?.JapaneseVoice?.Data?.Id, out var cardStaffId))
                await Shell.Current.GoToAsync($"staff?id={cardStaffId}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnJapaneseVoiceTapped: " + ex.Message);
        }
    }

    private void OnSeeAllCharactersClicked(object sender, EventArgs e)
    {
        _ = SelectTabAsync(6, 1);
        if (Vm != null)
        {
            _charactersShown = Math.Max(_charactersShown, 60);
            _ = Vm.LoadFullCharactersAsync();
        }
    }

    private void OnSeeAllStaffClicked(object sender, EventArgs e)
    {
        _ = SelectTabAsync(7, 1);
        if (Vm != null)
        {
            _staffShown = Math.Max(_staffShown, 60);
            _ = Vm.LoadFullStaffAsync();
        }
    }

    private async void OnShowAllCharactersClicked(object sender, EventArgs e)
    {
        if (Vm == null)
            return;
        _charactersShown = MALPlus.XShared.Comm.Anime.AnimeCharactersStaffQuery.MaxCharacterPairs;
        await Vm.LoadFullCharactersAsync();
    }

    private async void OnShowAllStaffClicked(object sender, EventArgs e)
    {
        if (Vm == null)
            return;
        _staffShown = MALPlus.XShared.Comm.Anime.AnimeCharactersStaffQuery.MaxStaff;
        await Vm.LoadFullStaffAsync();
    }

    private static int ResolveCharacterId(object item) => item switch
    {
        AnimeCharacterCard card => ResolveStringId(card.AnimeCharacter?.Data?.Id),
        MangaCharacterCard mangaCard => ResolveStringId(mangaCard.Id),
        _ => 0
    };

    private static int ResolveStaffId(object item) => item switch
    {
        StaffCard card => ResolveStringId(card.Id),
        _ => 0
    };

    private static int ResolveStringId(string value) => int.TryParse(value, out var id) ? id : 0;

    private static void ClearSenderSelection(object sender)
    {
        if (sender is CollectionView collectionView)
            collectionView.SelectedItem = null;
    }

    private static async Task NavigateToCharacter(int id)
    {
        try
        {
            await Shell.Current.GoToAsync($"character?id={id}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPlus character nav failed: " + ex.Message);
        }
    }

    private static async Task NavigateToStaff(int id)
    {
        try
        {
            await Shell.Current.GoToAsync($"staff?id={id}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPlus staff nav failed: " + ex.Message);
        }
    }

    private void OnMangaAuthorTapped(object sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is AnimeDetailsPageViewModel.MangaAuthorProfile author && author.Id > 0)
            _ = NavigateToStaff(author.Id);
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
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPlus author work nav failed: " + ex.Message);
        }
    }

    private static bool TryGetNavigationId(object value, out int id)
    {
        if (value is int numericId)
        {
            id = numericId;
            return id > 0;
        }
        return int.TryParse(value as string, out id) && id > 0;
    }
}

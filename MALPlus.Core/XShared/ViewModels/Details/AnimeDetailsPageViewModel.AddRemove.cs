using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        #region Add/Remove

        private async void AddAnime()
        {
            await AddAnimeAsync();
        }

        /// <summary>
        ///     Puts the entry on the list and answers whether it worked.
        /// </summary>
        /// <remarks>
        ///     Public so a caller can wait for it. <see cref="AddAnimeCommand" /> is async void, and
        ///     anything that has to happen after the entry exists has to be able to happen after the
        ///     entry really is there: the add finishes by pushing its own update built from
        ///     <c>Settings.DefaultStatusAfterAdding</c>, so a status set alongside it is overwritten.
        /// </remarks>
        public async Task<bool> AddToListAsync(AnimeStatus? initialStatus = null)
        {
            if (!AddAnimeVisibility)
                return true;
            return await AddAnimeAsync(initialStatus);
        }

        /// <summary>
        ///     Puts the entry on the list, and says whether it worked.
        /// </summary>
        /// <remarks>
        ///     A Task because the stepper's plus needs it: off the list, counting an episode is the
        ///     thing that puts the entry on, so it has to be able to wait for the add to land before
        ///     it increments anything. The old wrapper could not be waited on and incrementing through
        ///     it counted into an entry that did not exist yet.
        /// </remarks>
        private async Task<bool> AddAnimeAsync(AnimeStatus? initialStatus = null)
        {
            var targetStatus = initialStatus ?? Settings.DefaultStatusAfterAdding;
            LoadingUpdate = true;
            IsAddAnimeButtonEnabled = false;
            var response = AnimeMode
                ? await new AnimeAddQuery(Id.ToString(), targetStatus).GetRequestResponse()
                : await new MangaAddQuery(Id.ToString(), targetStatus).GetRequestResponse();
            LoadingUpdate = false;
            IsAddAnimeButtonEnabled = true;
            if (Settings.SelectedApiType == ApiType.Mal && !response.Contains("Created") && AnimeMode)
                return false;
            AddAnimeVisibility = false;
            AnimeType typeA;
            MangaType typeM;
            var type = 0;
            try
            {
                if (AnimeMode)
                {
                    Enum.TryParse(Type, out typeA);
                    type = (int) typeA;
                }
                else
                {
                    Enum.TryParse(Type.Replace("-", ""), out typeM);
                    type = (int) typeM;
                }
            }
            catch (Exception)
            {
                //who knows what MAL has thrown at us...
            }


            var startDate = AnimeItemViewModel.InvalidStartEndDate;
            if (Settings.SetStartDateOnListAdd)
            {
                startDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
                _startDateTimeOffset = DateTimeOffset.Now; //update without mal-update
                RaisePropertyChanged(() => StartDateTimeOffset);
            }
            var animeItem = AnimeMode
                ? new AnimeItemAbstraction(true, new AnimeLibraryItemData
                {
                    Title = Title,
                    ImgUrl = _imgUrl,
                    Type = type,
                    Id = Id,
                    AllEpisodes = AllEpisodes,
                    MalId = MalId,
                    GlobalScore = _globalScore,
                    MyStatus = targetStatus,
                    MyEpisodes = 0,
                    MyScore = 0,
                    MyStartDate = startDate,
                    MyEndDate = AnimeItemViewModel.InvalidStartEndDate
                })
                : new AnimeItemAbstraction(true, new MangaLibraryItemData
                {
                    Title = Title,
                    ImgUrl = _imgUrl,
                    Type = type,
                    Id = Id,
                    AllEpisodes = AllEpisodes,
                    MalId = MalId,
                    GlobalScore = _globalScore,
                    MyStatus = targetStatus,
                    MyEpisodes = 0,
                    MyScore = 0,
                    MyStartDate = startDate,
                    MyEndDate = AnimeItemViewModel.InvalidStartEndDate,
                    AllVolumes = AllVolumes,
                    MyVolumes = MyVolumes
                });
            _animeItemReference = animeItem.ViewModel;
            EnsureAirItemSubscription();

            MyScore = 0;
            MyStatus = targetStatus;
            MyEpisodes = 0;
            GlobalScore = _globalScore;
            var itemVm = _animeItemReference as AnimeItemViewModel;
            if (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) && itemVm != null)
                itemVm.Airing = true;
            ResourceLocator.AnimeLibraryDataStorage.AddAnimeEntry(animeItem);
            MyDetailsVisibility = true;
            PopulateStartEndDates();
            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            // The new item has never run the visibility pass, so its plus is still dead and the
            // stepper stays a counter with nothing to change it. Run it before the notifications,
            // because they only re-read the flags the pass sets.
            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);

            if (!initialStatus.HasValue)
            {
                if (AnimeMode)
                    await new AnimeUpdateQuery(_animeItemReference).GetRequestResponse();
                else
                    await new MangaUpdateQuery(_animeItemReference).GetRequestResponse();
            }

            return true;
        }

        public void CurrentAnimeHasBeenAddedToList(IAnimeData reference)
        {
            _animeItemReference = reference;
            EnsureAirItemSubscription();
            MyDetailsVisibility = true;
            AddAnimeVisibility = false;
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);
        }

        private void RemoveAnime()
        {
            if (_animeItemReference == null)
                return;
            ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput(
                "Are you sure about deleting this entry from your list?", "You are about to remove this entry!",
                "I'm sure", "Cancel",
                async () =>
                {
                    LoadingUpdate = true;
                    IsRemoveAnimeButtonEnabled = false;

                    var response = AnimeMode
                        ? await new AnimeRemoveQuery(Id.ToString()).GetRequestResponse()
                        : await new MangaRemoveQuery(Id.ToString()).GetRequestResponse();

                    LoadingUpdate = false;
                    IsRemoveAnimeButtonEnabled = true;

                    // The counters, the score, the note and the tags are all entry state, and leaving
                    // them behind is what made the hero keep saying "Plan to watch" with a stale episode
                    // count next to it: AddAnimeVisibility turned the word over, but nothing below it
                    // was cleared. Reached the same way an entry that was never added starts.
                    var item = _animeItemReference as AnimeItemViewModel;
                    if (item != null)
                    {
                        item.MyEpisodes = 0;
                        item.MyScore = 0;
                        item.Comment = string.Empty;
                        item.Notes = string.Empty;
                        item.ParentAbstraction.LastWatched = DateTime.MinValue;
                    }

                    _animeLibraryDataStorage.RemoveAnimeEntry(
                        item?.ParentAbstraction);

                    item?.SetAuthStatus(false, true);
                    AddAnimeVisibility = true;
                    IsAddAnimeButtonEnabled = true;
                    MyDetailsVisibility = false;

                    // Everything the hero and the cards bind, told in one go. Each of these is computed
                    // from the state just cleared, and a computed property that nothing notifies keeps
                    // painting the value it had until the cell happens to be recycled.
                    RaisePropertyChanged(() => MyEpisodes);
                    RaisePropertyChanged(() => MyEpisodesBind);
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                    RaisePropertyChanged(() => MyScore);
                    RaisePropertyChanged(() => MyScoreBind);
                    RaisePropertyChanged(() => IsMyScoreSet);
                    RaisePropertyChanged(() => Comment);
                    RaisePropertyChanged(() => HasComment);
                    RaisePropertyChanged(() => TagsText);
                    RaisePropertyChanged(() => HasTags);
                    UpdateAnimeReferenceUiBindings(Id);
                });
        }

        #endregion
    }
}

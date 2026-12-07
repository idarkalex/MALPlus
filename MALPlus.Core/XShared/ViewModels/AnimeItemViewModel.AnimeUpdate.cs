using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels
{
    public partial class AnimeItemViewModel
    {
        #region AnimeUpdate

        private Query GetAppropriateUpdateQuery(int? rewatched = null)
        {
            ParentAbstraction.LastWatched = DateTime.Now;
            if (ParentAbstraction.RepresentsAnime)
                return rewatched.HasValue ? new AnimeUpdateQuery(this, rewatched.Value) : new AnimeUpdateQuery(this);
            return rewatched.HasValue ? new MangaUpdateQuery(this, rewatched.Value) : new MangaUpdateQuery(this);
        }

        #region Watched

        private bool _incrementing;
        private bool _decrementing;
        private async void IncrementWatchedEp()
        {
            if(_incrementing || IncrementEpsVisibility == false || (AllEpisodesFocused != 0 && MyEpisodesFocused == AllEpisodesFocused))
                return;
            _incrementing = true;
            LoadingUpdate = true;
            var askedStatus = false;
            if (MyStatus ==  AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold))
            {
                // Finishing the series outranks being moved to watching, and it is the only thing asked
                // when this tap is the one that completes it. The two were separate decisions before and
                // a series of one episode got neither: the question about watching was skipped precisely
                // on the tap that would have completed it, and the completion prompt was gated behind
                // there being more than one episode, which is never true of a film or an ONA.
                var willComplete = AllEpisodesFocused != 0 && MyEpisodesFocused + 1 == AllEpisodesFocused;
                askedStatus = true;
                if (willComplete)
                    PromptForStatusChange(AnimeStatus.Completed);
                else
                    PromptForStatusChange(AnimeStatus.Watching);
            }

            MyEpisodesFocused++;
            AdjustIncrementButtonsVisibility();
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
            {
                MyEpisodes--; // Shouldn't occur really , but hey shouldn't and MAL api goes along very well.
                AdjustIncrementButtonsVisibility();
            }
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewEpisodes = MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }

            ParentAbstraction.LastWatched = DateTime.Now;

            // The prompt above already handled the completion for an entry that was off to be watched or
            // dropped, and it asked it before the count changed so it could read the tap correctly.
            // This is the other case: the entry was already following and this tap finished it.
            if (!askedStatus && MyEpisodesFocused == AllEpisodesFocused && AllEpisodesFocused != 0)
                PromptForStatusChange( AnimeStatus.Completed);

            AdjustIncrementButtonsVisibility();
            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            LoadingUpdate = false;
            _incrementing = false;
        }

        private async void DecrementWatchedEp()
        {
            if (_decrementing || DecrementEpsVisibility == false || MyEpisodesFocused == 0)
                return;
            _decrementing = true;
            LoadingUpdate = true;
            MyEpisodesFocused--;
            AdjustIncrementButtonsVisibility();
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
            {
                MyEpisodesFocused++;
                AdjustIncrementButtonsVisibility();
            }
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }

            AdjustIncrementButtonsVisibility();
            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            _decrementing = false;
            LoadingUpdate = false;
        }




        public async void ChangeWatchedEps()
        {
            int watched;
            if (!int.TryParse(WatchedEpsInput, out watched))
            {
                WatchedEpsInputNoticeVisibility = true;
                return;
            }
            if (watched >= 0 && (_allEpisodes == 0 || watched <= _allEpisodes))
            {
                LoadingUpdate = true;
                WatchedEpsInputNoticeVisibility = false;
                var prevWatched = MyEpisodesFocused;

                var trigCompleted = true;
                if (MyStatus == AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                    (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold))
                {
                    if (MyEpisodesFocused + watched != AllEpisodesFocused || AllEpisodesFocused == 0) //avoid double status change when show is going to be completed immediatelly
                    {
                        trigCompleted = AllEpisodes > 1;
                        PromptForStatusChange(AllEpisodes == 1 ? AnimeStatus.Completed : AnimeStatus.Watching);
                    }
                }

                MyEpisodesFocused = watched;
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                CoreLog.Info("AnimeItem", $"ChangeWatchedEps id={Id} watched={watched} total={_allEpisodes} input='{WatchedEpsInput}' response={response} api={Settings.SelectedApiType}");
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyEpisodesFocused = prevWatched;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyEpisodesFocused,
                        TotalEpisodes = AllEpisodesFocused,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = ParentAbstraction.RepresentsAnime,
                        IsVolumes = Settings.MangaFocusVolumes,
                        ImageUrl = MalImageUrl.Normalize(ImgUrl),
                        Type = Type,
                        SeasonTag = ResolveShareSeasonTag(),
                        GlobalScore = ResolveShareGlobalScore()
                    });
                }
                AdjustIncrementButtonsVisibility();
                ParentAbstraction.LastWatched = DateTime.Now;

                if (trigCompleted && MyEpisodesFocused == AllEpisodesFocused && AllEpisodesFocused != 0)
                    PromptForStatusChange(AnimeStatus.Completed);

                LoadingUpdate = false;
                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }
        }

        #endregion

        private void ChangeStatus(string status)
        {
            ChangeStatus((AnimeStatus)Utils.Utilities.StatusToInt(status));
        }


        public async void ChangePriority(AnimePriority priority)
        {
            //await ResourceLocator.MessageDialogProvider.ShowMessageDialogAsync(
            //    "Sorry, but the current MAL api is bugged and does not allow to change priority.", "Error");
            //return; //TODO Change when api is fixed

            LoadingUpdate = true;

            var myPrevPriority = Priority;

            Priority = priority;

            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                Priority = myPrevPriority;

            LoadingUpdate = false;
        }

        public async void ChangeStatus(AnimeStatus status)
        {
            LoadingUpdate = true;
            var myPrevStatus = MyStatus;
            MyStatus = status;
            var stat =  status;
            if (Settings.SetStartDateOnWatching && stat == AnimeStatus.Watching &&
                (Settings.OverrideValidStartEndDate || ParentAbstraction.MyStartDate == AnimeItemViewModel.InvalidStartEndDate))
                StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            else if (Settings.SetEndDateOnDropped && stat == AnimeStatus.Dropped &&
                     (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate))
                EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            else if (Settings.SetEndDateOnCompleted &&  stat == AnimeStatus.Completed &&
                     (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(ParentAbstraction.MyEndDate)))
                EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");

            //in case of series having one episode
            if(AllEpisodes == 1 && myPrevStatus == AnimeStatus.PlanToWatch && stat == AnimeStatus.Completed)
                if(Settings.SetStartDateOnWatching && (Settings.OverrideValidStartEndDate || ParentAbstraction.MyStartDate == "0000-00-00"))
                    StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");

            if (IsRewatching)
            {
                if (stat == AnimeStatus.Completed)
                {
                    RewatchingCount++;
                    var label = ParentAbstraction.RepresentsAnime ? "Rewatch" : "Reread";
                    ResourceLocator.DispatcherAdapter.Run(() =>
                        ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {RewatchingCount}."));
                }
                if (AllEpisodes != 0 && stat == AnimeStatus.Completed)
                    MyEpisodes = AllEpisodes;
                IsRewatching = false;
            }

            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            var response = await GetAppropriateUpdateQuery(RewatchingCount).GetRequestResponse();
            CoreLog.Info("AnimeItem", $"ChangeStatus id={Id} status={MyStatus} prev={myPrevStatus} response={response} api={Settings.SelectedApiType}");
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyStatus = myPrevStatus;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    NewEpisodes = MyStatus == AnimeStatus.Completed && AllEpisodesFocused > 0 ? AllEpisodesFocused : MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }
            if (MyStatus == AnimeStatus.Completed && _allEpisodes != 0)
                 PromptForWatchedEpsChange(_allEpisodes);

            if (Settings.DisplayScoreDialogAfterCompletion && MyStatus == AnimeStatus.Completed && Math.Abs(MyScore) < .001)
                PromptForScoreChange();

            LoadingUpdate = false;
        }

        public async void ChangeScore(object score)
        {
            LoadingUpdate = true;
            var myPrevScore = MyScore;
            if (Settings.SelectedApiType == ApiType.Hummingbird)
            {
                MyScore = (float) Convert.ToDouble(score as string)/2;
                if (MyScore == myPrevScore)
                    MyScore = 0;
            }
            else
            {
                MyScore = Convert.ToInt32(score as string);
            }
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            CoreLog.Info("AnimeItem", $"ChangeScore id={Id} score={MyScore} prev={myPrevScore} response={response} api={Settings.SelectedApiType}");
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyScore = myPrevScore;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeScoreChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    NewEpisodes = MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }
            LoadingUpdate = false;
        }

        public async Task ChangeCommentAsync(string value)
        {
            var prev = Comment;
            Comment = value ?? "";
            LoadingUpdate = true;
            try
            {
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                {
                    Comment = prev;
                }
                else
                {
                    ViewModelLocator.AnimeDetails?.UpdateAnimeReferenceUiBindings(Id);
                }
            }
            catch (Exception ex)
            {
                Comment = prev;
                CoreLog.Warn("AnimeItem", $"MALPLUS ChangeCommentAsync failed for {Id}: {ex.Message}");
            }
            finally
            {
                LoadingUpdate = false;
            }
        }

        public async Task ChangeTagsAsync(string value)
        {
            var prev = Notes;
            var cleaned = string.Join(",",
                (value ?? "")
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Trim())
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase));
            Notes = cleaned;
            LoadingUpdate = true;
            try
            {
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                {
                    Notes = prev;
                }
                else
                {
                    ViewModelLocator.AnimeDetails?.UpdateAnimeReferenceUiBindings(Id);
                }
            }
            catch (Exception ex)
            {
                Notes = prev;
                CoreLog.Warn("AnimeItem", $"MALPLUS ChangeTagsAsync failed for {Id}: {ex.Message}");
            }
            finally
            {
                LoadingUpdate = false;
            }
        }

        private async void AddThisToMyList()
        {
            LoadingUpdate = true;
            var response =
                ParentAbstraction.RepresentsAnime
                    ? await new AnimeAddQuery(Id.ToString()).GetRequestResponse()
                    : await new MangaAddQuery(Id.ToString()).GetRequestResponse();
            LoadingUpdate = false;
            if (Settings.SelectedApiType == ApiType.Mal && !response.Contains("Created"))
                return;
            var startDate = "0000-00-00";
            if (Settings.SetStartDateOnListAdd)
                startDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            var animeItem = ParentAbstraction.RepresentsAnime
               ? new AnimeLibraryItemData
               {
                   Title = Title,
                   ImgUrl = ImgUrl,
                   Type = ParentAbstraction.Type,
                   Id = Id,
                   AllEpisodes = AllEpisodes,
                   MalId = ParentAbstraction.MalId,
                   MyStatus = Settings.DefaultStatusAfterAdding,
                   MyEpisodes = 0,
                   MyScore = 0,
                   MyStartDate = startDate,
                   MyEndDate = AnimeItemViewModel.InvalidStartEndDate
               }
               : new MangaLibraryItemData
               {
                   Title = Title,
                   ImgUrl = ImgUrl,
                   Type = ParentAbstraction.Type,
                   Id = Id,
                   AllEpisodes = AllEpisodes,
                   MalId = ParentAbstraction.MalId,
                   MyStatus = Settings.DefaultStatusAfterAdding,
                   MyEpisodes = 0,
                   MyScore = 0,
                   MyStartDate = startDate,
                   MyEndDate = AnimeItemViewModel.InvalidStartEndDate,
                   AllVolumes = AllVolumes,
                   MyVolumes = MyVolumes
               };
            ParentAbstraction.EntryData = animeItem;
            _seasonalState = false;

            MyScore = 0;
            MyStatus = Settings.DefaultStatusAfterAdding;
            MyEpisodes = 0;
            if (Settings.SetStartDateOnListAdd)
                ParentAbstraction.MyStartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            if (ParentAbstraction.RepresentsAnime)
                MyVolumes = 0;

            AllowItemManipulation = true;
            AddToListVisibility = false;
            ResourceLocator.AnimeLibraryDataStorage.AddAnimeEntry(ParentAbstraction);
            await Task.Delay(10);
            RaisePropertyChanged(() => MyStatusBindShort);
            RaisePropertyChanged(() => MyStatusBind);
            UpdateButtonsVisibility = true;
            SetAuthStatus(true);
            if (ViewModelLocator.AnimeDetails.Id == Id)
                ViewModelLocator.AnimeDetails.CurrentAnimeHasBeenAddedToList(this);

            if(ParentAbstraction.RepresentsAnime)
                await new AnimeUpdateQuery(this).GetRequestResponse();
            else
                await new MangaUpdateQuery(this).GetRequestResponse();
        }

        /// <summary>
        ///     Applies a Top or Seasonal payload to a card that already exists.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This runs when the card is REUSED, which is the whole point of the reuse: the card
        ///     already carries the user's progress, score and notes, and throwing that away to rebuild
        ///     it is what Seasonal had to give up to get correct data. The cost of reusing is that
        ///     anything this does not touch keeps its old value, so everything the incoming payload
        ///     actually carries has to be written here.
        ///     </para>
        ///     <para>
        ///     It only refreshed the score. Title, poster and episode count came from whichever list
        ///     created the view, so an anime that appears in two lists kept the first one's title and
        ///     image, and the grid showed the wrong poster under a title that no longer matched. The
        ///     user's own fields (MyScore, MyStatus, MyEpisodes, Notes) are deliberately not written:
        ///     those are theirs, not the panel's.
        ///     </para>
        /// </remarks>
        public void UpdateWithSeasonData(SeasonalAnimeData data, bool updateScore)
        {
            if (updateScore)
                GlobalScore = data.Score;

            // From the payload, so a card that arrives through a different list shows that list's own
            // data. Title and image only, when they actually differ, so a bind is not raised per cell on
            // a list where nothing moved.
            if (!string.IsNullOrWhiteSpace(data.Title) && data.Title != Title)
                Title = data.Title;
            if (!string.IsNullOrWhiteSpace(data.ImgUrl) && data.ImgUrl != ImgUrl)
                ImgUrl = data.ImgUrl;

            // Episode count lives on the abstraction, which is what the card reads through, and it is
            // the number the new list arrived with rather than the one the old list had.
            if (int.TryParse(data.Episodes, out var episodes) &&
                episodes != ParentAbstraction.AllEpisodes)
            {
                ParentAbstraction.SetEpisodesForPanel(episodes);
                RaisePropertyChanged(() => AllEpisodes);
                RaisePropertyChanged(() => AllEpisodesFocused);
            }

            if (!Auth)
            {
                UpdateButtonsVisibility = false;
                _seasonalState = true;
            }
            RaisePropertyChanged(() => MyEpisodesBind);
        }
        #endregion
    }
}

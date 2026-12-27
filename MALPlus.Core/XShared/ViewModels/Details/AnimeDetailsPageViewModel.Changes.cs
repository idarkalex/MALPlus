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
        #region ChangeStuff

        #region IncrementDecrementRelay

        public bool IsIncrementButtonEnabled
        {
            get
            {
                if (AddAnimeVisibility)
                    return Credentials.Authenticated;
                if (!Credentials.Authenticated)
                    return false;
                if (AllEpisodes != 0 && MyEpisodes >= AllEpisodes)
                    return false;
                return true;
            }
        }

        public bool IsDecrementButtonEnabled
        {
            get
            {
                if (AddAnimeVisibility)
                    return false;
                if (!Credentials.Authenticated)
                    return false;
                if (MyEpisodes <= 0)
                    return false;
                return true;
            }
        }

        private ICommand _incrementEpsCommand;
        private ICommand _decrementEpsCommand;

        /// <summary>
        ///     The stepper's plus, held in a field rather than built on each read.
        /// </summary>
        /// <remarks>
        ///     RelayCommand keeps what it runs in a WeakAction, so a command built in a property getter and
        ///     handed straight to the platform holds nothing: the collector takes the delegate and Execute
        ///     becomes a silent no-op that still answers CanExecute true. The binding asks for the command
        ///     whenever it re-evaluates, so this used to work and then stop, with nothing logged and
        ///     nothing visibly wrong. That is why the plus and the minus sometimes did nothing at all.
        /// </remarks>
        public ICommand IncrementEpsCommand => _incrementEpsCommand ?? (_incrementEpsCommand =
            new RelayCommand(async () =>
            {
                // Off the list, the plus is the way in. The pill used to turn into a "start watching"
                // button in that state, so counting an episode meant leaving the stepper, and an entry
                // with a progress of one could not be made from the page that shows the progress.
                if (AddAnimeVisibility && !await AddAnimeAsync())
                    return;

                if (IsRewatching && AllEpisodes != 0 && MyEpisodes + 1 >= AllEpisodes)
                {
                    await CompleteRewatchAsync();
                    return;
                }

                (_animeItemReference as AnimeItemViewModel)?.IncrementWatchedCommand.Execute(null);
                UpdateAnimeReferenceUiBindings(Id);
            }));

        public ICommand DecrementEpsCommand => _decrementEpsCommand ?? (_decrementEpsCommand =
            new RelayCommand(() =>
            {
                (_animeItemReference as AnimeItemViewModel)?.DecrementWatchedCommand.Execute(null);
                UpdateAnimeReferenceUiBindings(Id);
            }));

        #endregion

        private Query GetAppropriateUpdateQuery(int? rewatchCount = null)
        {
            try
            {
                if (AnimeItemReference is AnimeItemViewModel vm)
                    vm.ParentAbstraction.LastWatched = DateTime.Now;

                if (rewatchCount == null)
                {
                    if (AnimeMode)
                        return new AnimeUpdateQuery(_animeItemReference);
                    return new MangaUpdateQuery(_animeItemReference);
                }
                else
                {
                    if (AnimeMode)
                        return new AnimeUpdateQuery(_animeItemReference, rewatchCount.Value);
                    return new MangaUpdateQuery(_animeItemReference, rewatchCount.Value);
                }
            }
            catch (Exception)
            {
                ResourceLocator.DispatcherAdapter.Run(() => ResourceLocator.SnackbarProvider.ShowText("Failed to update the entry."));
                return null;
            }
        }

        private async void LaunchUpdate()
        {
            LoadingUpdate = true;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
        }

        public async void ChangeStatus(AnimeStatus status)
        {
            LoadingUpdate = true;
            var prevStatus = MyStatus;
            MyStatus = status;

            if (Settings.SetStartDateOnWatching && MyStatus == AnimeStatus.Watching &&
                (Settings.OverrideValidStartEndDate || !StartDateValid))
            {
                _startDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StartDateValid = true;
                RaisePropertyChanged(() => StartDateTimeOffset);
                RaisePropertyChanged(() => MyStartDate);
            }
            else if (Settings.SetEndDateOnDropped && MyStatus == AnimeStatus.Dropped &&
                     (Settings.OverrideValidStartEndDate || !EndDateValid))
            {
                _endDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                EndDateValid = true;
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
            }
            else if (Settings.SetEndDateOnCompleted && MyStatus == AnimeStatus.Completed &&
                     (Settings.OverrideValidStartEndDate || !EndDateValid))
            {
                if (prevStatus == AnimeStatus.PlanToWatch) //we have just insta completed the series
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate =
                        DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;
                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                }
                _endDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                EndDateValid = true;
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
            }

            //in case of series having one episode
            if (AllEpisodes == 1 && prevStatus == AnimeStatus.PlanToWatch && MyStatus == AnimeStatus.Completed)
                if (Settings.SetStartDateOnWatching &&
                    (Settings.OverrideValidStartEndDate || _animeItemReference.StartDate == AnimeItemViewModel.InvalidStartEndDate))
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate =
                        DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;
                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                }

            if (_animeItemReference.IsRewatching)
            {
                if (status == AnimeStatus.Completed)
                {
                    var newCount = RewatchCount + 1;
                    _animeItemReference.RewatchingCount = newCount;
                    if (!EndDateValid || Settings.OverrideValidStartEndDate)
                    {
                        _endDateTimeOffset = DateTimeOffset.Now;
                        _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        EndDateValid = true;
                        RaisePropertyChanged(() => EndDateTimeOffset);
                        RaisePropertyChanged(() => MyEndDate);
                        UpdateUserDatesInDetailsRows();
                    }
                    var label = AnimeMode ? "Rewatch" : "Reread";
                    ResourceLocator.DispatcherAdapter.Run(() =>
                        ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {newCount}."));
                    RaisePropertyChanged(() => RewatchCount);
                }
                if (_animeItemReference.AllEpisodes != 0)
                    MyEpisodes = _animeItemReference.AllEpisodes;
                _animeItemReference.IsRewatching = false;
                RaisePropertyChanged(() => IsRewatching);
                RaisePropertyChanged(() => MyStatusBind);
            }

            var response = await GetAppropriateUpdateQuery(_animeItemReference?.RewatchingCount).GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyStatus = prevStatus;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = AnimeMode,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyStatus == AnimeStatus.Completed && AllEpisodes > 0 ? AllEpisodes : MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }

            if (_animeItemReference is AnimeItemViewModel vm)
            {
                if (MyStatus == AnimeStatus.Completed && MyEpisodes != AllEpisodes && AllEpisodes != 0)
                {
                    vm.PromptForWatchedEpsChange(AnimeMode ? AllEpisodes : (Settings.MangaFocusVolumes ? AllVolumes : AllEpisodes));
                    RaisePropertyChanged(() => MyEpisodesBind);
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                }

                if (MyStatus == AnimeStatus.Completed && Math.Abs(MyScore) < .0001 && Settings.DisplayScoreDialogAfterCompletion)
                {
                    vm.PromptForScoreChange();
                }
            }

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);
            LoadingUpdate = false;
        }

        private async void ChangeScore(float score)
        {
            LoadingUpdate = true;
            var prevScore = MyScore;
            if (Settings.SelectedApiType == ApiType.Hummingbird)
            {
                MyScore = score/2;
                if (MyScore == prevScore)
                    MyScore = 0;
            }
            else
            {
                MyScore = score;
            }

            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyScore = prevScore;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeScoreChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int) MyScore,
                    Id = Id,
                    IsAnime = AnimeMode,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }
            LoadingUpdate = false;
        }

        private async void ChangeNotes()
        {
            LoadingUpdate = true;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
        }

        /// <summary>
        ///     Saves the free text note to MAL.
        /// </summary>
        /// <remarks>
        ///     Separate from <see cref="ChangeNotes" /> because <c>Notes</c> is the tag list, and the
        ///     two are separate fields on MAL's own edit form.
        /// </remarks>
        public async Task ChangeCommentAsync(string value)
        {
            if (_animeItemReference == null)
                return;

            LoadingUpdate = true;
            // Set on the item, not only here: the poster card binds HasNote and the list behind the
            // details page has to redraw its icons without being reopened.
            _animeItemReference.Comment = value ?? "";
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
            RaisePropertyChanged(() => Comment);
            RaisePropertyChanged(() => HasComment);
        }

        /// <summary>MAL's free text note for this entry, empty when there is none.</summary>
        public string Comment => _animeItemReference?.Comment ?? "";

        /// <summary>Bound by the poster card. True once the entry carries a note.</summary>
        public bool HasComment => !string.IsNullOrWhiteSpace(Comment);

        /// <summary>
        ///     The tags as the single comma joined field MAL stores them in.
        /// </summary>
        public string TagsText => _animeItemReference?.Notes ?? "";

        /// <summary>
        ///     Saves the whole tag list in one go.
        /// </summary>
        /// <remarks>
        ///     The per tag commands already existed and still do, but editing the field the way MAL
        ///     shows it is one write rather than a remove plus an append for every word typed.
        /// </remarks>
        public async Task ChangeTagsAsync(string value)
        {
            if (_animeItemReference == null)
                return;

            var cleaned = string.Join(",",
                (value ?? "")
                    .Split(',')
                    .Select(t => t.Trim())
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase));

            LoadingUpdate = true;
            _animeItemReference.Notes = cleaned;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
            RaisePropertyChanged(() => TagsText);
            RaisePropertyChanged(() => HasTags);
        }

        /// <summary>Bound by the poster card. True once the entry carries at least one tag.</summary>
        public bool HasTags => !string.IsNullOrWhiteSpace(_animeItemReference?.Notes);

        public int RewatchCount => _animeItemReference?.RewatchingCount ?? 0;

        private async void ChangeRewatching(bool state)
        {
            LoadingUpdate = true;
            IsRewatchingButtonEnabled = false;

            if (_animeItemReference != null)
            {
                _animeItemReference.IsRewatching = state;
            }

            if (state)
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyEpisodes = 0;
            }
            else if (_animeItemReference != null && _animeItemReference.AllEpisodes != 0)
            {
                _animeItemReference.MyEpisodes = _animeItemReference.AllEpisodes;
            }
            await GetAppropriateUpdateQuery().GetRequestResponse();
            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            if (IsRewatching)
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.StartedRewatching, new AnimeShareDiff
                {
                    Id = Id,
                    IsAnime = AnimeMode,
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }

            IsRewatchingButtonEnabled = true;
            LoadingUpdate = false;
        }

        /// <summary>
        ///     Sets the rewatch, or reread, count from the options panel.
        ///     <para>
        ///     Public because the overflow menu offers it as a submenu. The work itself was already
        ///     here and private, reachable only from a stepper nobody had rebuilt.
        ///     </para>
        /// </summary>
        public Task<bool> SetRewatchCountAsync(int count)
        {
            return ChangeRewatchingCountAsync(count);
        }

        public void SetRewatchCount(int count)
        {
            _ = ChangeRewatchingCountAsync(count);
        }

        private void ChangeRewatchingCount(int count)
        {
            _ = ChangeRewatchingCountAsync(count);
        }

        private async Task<bool> ChangeRewatchingCountAsync(int count)
        {
            var query = GetAppropriateUpdateQuery(count);

            if(query == null)
                return false;
            LoadingUpdate = true;
            var response = await query.GetRequestResponse();
            LoadingUpdate = false;

            if (response == "Updated")
            {
                if (_animeItemReference != null)
                {
                    _animeItemReference.RewatchingCount = count;
                }
                RaisePropertyChanged(() => RewatchCount);

                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.ChangedRewatchingCount, new AnimeShareDiff
                {
                    Id = Id,
                    IsAnime = AnimeMode,
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    RewatchCount = count,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
                return true;
            }
            return false;
        }

        public async Task StartRewatchingAsync(bool updateDates)
        {
            LoadingUpdate = true;
            IsRewatchingButtonEnabled = false;

            if (_animeItemReference != null)
            {
                _animeItemReference.IsRewatching = true;
                _animeItemReference.MyEpisodes = 0;

                if (updateDates)
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;

                    _endDateTimeOffset = DateTimeOffset.MinValue;
                    _animeItemReference.EndDate = "";
                    EndDateValid = false;

                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => EndDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                    RaisePropertyChanged(() => MyEndDate);
                    UpdateUserDatesInDetailsRows();
                }
            }

            await GetAppropriateUpdateQuery().GetRequestResponse();

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);

            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.StartedRewatching, new AnimeShareDiff
            {
                Id = Id,
                IsAnime = AnimeMode,
                Title = Title,
                NewStatus = MyStatus,
                NewScore = (int)MyScore,
                ImageUrl = _imgUrl,
                Type = Type,
                NewEpisodes = MyEpisodes,
                TotalEpisodes = AllEpisodes,
                GlobalScore = GlobalScore,
                SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
            });

            IsRewatchingButtonEnabled = true;
            LoadingUpdate = false;
        }

        public async Task CompleteRewatchAsync()
        {
            LoadingUpdate = true;
            var newCount = RewatchCount + 1;

            if (_animeItemReference != null)
            {
                _animeItemReference.RewatchingCount = newCount;
                _animeItemReference.IsRewatching = false;
                if (AllEpisodes != 0)
                    _animeItemReference.MyEpisodes = AllEpisodes;
                _animeItemReference.MyStatus = AnimeStatus.Completed;

                if (!EndDateValid || Settings.OverrideValidStartEndDate)
                {
                    _endDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    EndDateValid = true;

                    RaisePropertyChanged(() => EndDateTimeOffset);
                    RaisePropertyChanged(() => MyEndDate);
                    UpdateUserDatesInDetailsRows();
                }
            }

            await GetAppropriateUpdateQuery(newCount).GetRequestResponse();

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);

            RaisePropertyChanged(() => RewatchCount);
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatus);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            var label = AnimeMode ? "Rewatch" : "Reread";
            ResourceLocator.DispatcherAdapter.Run(() =>
                ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {newCount}."));

            ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
            {
                Title = Title,
                NewStatus = AnimeStatus.Completed,
                NewScore = (int)MyScore,
                Id = Id,
                IsAnime = AnimeMode,
                RewatchCount = newCount,
                ImageUrl = _imgUrl,
                Type = Type,
                NewEpisodes = AllEpisodes > 0 ? AllEpisodes : MyEpisodes,
                TotalEpisodes = AllEpisodes,
                GlobalScore = GlobalScore,
                SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
            });

            LoadingUpdate = false;
        }

        private async void ChangeWatchedEps() //change from input
        {
            LoadingUpdate = true;
            int eps;
            if (!int.TryParse(WatchedEpsInput, out eps))
            {
                WatchedEpsInputNoticeVisibility = true;
                LoadingUpdate = false;
                return;
            }
            if (eps >= 0 && (AllEpisodes == 0 || eps <= AllEpisodes))
            {
                WatchedEpsInputNoticeVisibility = false;
                if (AddAnimeVisibility)
                {
                    if (!Credentials.Authenticated || eps == 0)
                    {
                        LoadingUpdate = false;
                        return;
                    }
                    if (!await AddAnimeAsync(Settings.DefaultStatusAfterAdding))
                    {
                        LoadingUpdate = false;
                        return;
                    }
                    LoadingUpdate = true;
                }
                var prevEps = MyEpisodes;
                MyEpisodes = eps;
                var query = GetAppropriateUpdateQuery();
                if (query == null)
                {
                    MyEpisodes = prevEps;
                    LoadingUpdate = false;
                    return;
                }
                var response = await query.GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyEpisodes = prevEps;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyEpisodes,
                        TotalEpisodes = AllEpisodes,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = AnimeMode,
                        ImageUrl = _imgUrl,
                        Type = Type,
                        GlobalScore = GlobalScore,
                        SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                    });
                }

                if (_animeItemReference is AnimeItemViewModel reference)
                {
                    // Same rule as the stepper: completing the series outranks being moved to
                    // watching, and a one episode series used to be excluded from the watching
                    // question by the AllEpisodes > 1 test, so it fell through to the completed one
                    // only when it was already the case. Completion is now decided first and asked
                    // once, whichever state the entry was in.
                    var completedNow = AllEpisodes != 0 && MyEpisodes == AllEpisodes;
                    if (completedNow)
                    {
                        if (IsRewatching)
                        {
                            await CompleteRewatchAsync();
                        }
                        else
                        {
                            reference.PromptForStatusChange(AnimeStatus.Completed);
                            RaisePropertyChanged(() => MyStatusBind);
                        }
                    }
                    else if (prevEps == 0 && MyEpisodes != AllEpisodes &&
                             (MyStatus == AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                              (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold)))
                    {
                        reference.PromptForStatusChange(AnimeStatus.Watching);
                        RaisePropertyChanged(() => MyStatusBind);
                    }
                    if (Settings.SelectedApiType == ApiType.Hummingbird)
                        reference.ParentAbstraction.LastWatched = DateTime.Now;
                }
                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            LoadingUpdate = false;
        }

        private async void ChangeReadVolumes()
        {
            LoadingUpdate = true;
            int vol;
            if (!int.TryParse(ReadVolumesInput, out vol))
            {
                WatchedEpsInputNoticeVisibility = true;
                LoadingUpdate = false;
                return;
            }
            if (vol >= 0 && (AllVolumes == 0 || vol <= AllVolumes))
            {
                WatchedEpsInputNoticeVisibility = false;
                if (AddAnimeVisibility)
                {
                    if (!Credentials.Authenticated || vol == 0)
                    {
                        LoadingUpdate = false;
                        return;
                    }
                    if (!await AddAnimeAsync(Settings.DefaultStatusAfterAdding))
                    {
                        LoadingUpdate = false;
                        return;
                    }
                    LoadingUpdate = true;
                }
                var prevVol = MyVolumes;
                MyVolumes = vol;
                var query = GetAppropriateUpdateQuery();
                if (query == null)
                {
                    MyVolumes = prevVol;
                    LoadingUpdate = false;
                    return;
                }
                var response = await query.GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyVolumes = prevVol;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyVolumes,
                        TotalEpisodes = AllVolumes,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = false,
                        IsVolumes = true,
                        ImageUrl = _imgUrl,
                        Type = Type,
                        GlobalScore = GlobalScore,
                        SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                    });
                }

                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }
            LoadingUpdate = false;
        }

        #endregion
    }
}

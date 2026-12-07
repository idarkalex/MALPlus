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
        #region Prompts

        public void PromptForStatusChange(AnimeStatus to)
        {
            try
            {
                if (MyStatus != AnimeStatus.Completed || !IsRewatching)
                    if (MyStatus == to)
                            return;
                if (!Settings.StatusPromptEnable)
                {
                    if(!Settings.StatusPromptProceedOnDisabled)
                        return;

                    ChangeStatus(to);
                    return;
                }
                // The old sheet asked "would you like to change current status?" over a "From / To" table, which
                // made the reader work out the question before answering it. The status being moved to is
                // already the only variable in the sentence, so it is the whole question now, and the
                // two answers sit on one row where they read as the two sides of it.
                var target = Utils.Utilities.StatusToString((int)to, !ParentAbstraction.RepresentsAnime);
                ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput(
                        "",
                        $"Change status to {target.ToLowerInvariant()}?","Yes","No", async () =>
                        {
                            if (to == AnimeStatus.Completed && IsRewatching)
                            {
                                IsRewatching = false;
                                RewatchingCount++;
                                if (AllEpisodes != 0)
                                {
                                    MyEpisodes = AllEpisodes;
                                }
                                MyStatus = AnimeStatus.Completed;
                                if (Settings.SetEndDateOnCompleted && (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(ParentAbstraction.MyEndDate)))
                                {
                                    EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
                                }
                                await GetAppropriateUpdateQuery(RewatchingCount).GetRequestResponse();

                                var label = ParentAbstraction.RepresentsAnime ? "Rewatch" : "Reread";
                                ResourceLocator.DispatcherAdapter.Run(() =>
                                    ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {RewatchingCount}."));

                                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                                {
                                    Title = Title,
                                    NewStatus = AnimeStatus.Completed,
                                    NewEpisodes = MyEpisodes,
                                    TotalEpisodes = AllEpisodes,
                                    NewScore = (int)MyScore,
                                    RewatchCount = RewatchingCount,
                                    Id = Id,
                                    IsAnime = ParentAbstraction.RepresentsAnime,
                                    IsVolumes = Settings.MangaFocusVolumes,
                                    ImageUrl = ImgUrl,
                                    Type = Type,
                                    SeasonTag = ResolveShareSeasonTag(),
                                    GlobalScore = ResolveShareGlobalScore()
                                });

                                AdjustIncrementButtonsVisibility();
                                ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);
                            }
                            else
                                ChangeStatus(to);
                        });
            }
            catch (Exception)
            {
                //TODO access denied excpetion? we can try that
            }

        }

        public void PromptForWatchedEpsChange(int to)
        {
            try
            {
                if (MyEpisodesFocused == to)
                    return;
                Action updateAction = async () =>
                {
                    var myPrevEps = MyEpisodesFocused;
                    MyEpisodesFocused = to;
                    var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                    if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                        MyEpisodesFocused = myPrevEps;

                    AdjustIncrementButtonsVisibility();
                };
                if (!Settings.WatchedEpsPromptEnable)
                {
                    if (!Settings.WatchedEpsPromptProceedOnDisabled)
                        return;

                    updateAction.Invoke();
                    return;
                }
                ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput($"From : {MyEpisodesFocused}\nTo : {to}",
                    $"Would you like to change {(ParentAbstraction.RepresentsAnime ? "EPISODES" : $"{"read " +(Settings.MangaFocusVolumes ? "volumes" : "chapters")}") } value?", "Yes", "No", updateAction);
            }
            catch (Exception)
            {

            }

        }

        public void PromptForScoreChange()
        {
            ResourceLocator.DialogsProvider.ShowScoreDialog(this);
        }

        #endregion
    }
}

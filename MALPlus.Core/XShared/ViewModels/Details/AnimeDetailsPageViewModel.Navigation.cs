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
        private void OpenMalPage()
        {
            if (Settings.SelectedApiType == ApiType.Mal)
            {
                _systemControlsLauncherService.LaunchUri(
                    new Uri($"https://myanimelist.net/{(AnimeMode ? "anime" : "manga")}/{Id}"));
            }
            else
            {
                _systemControlsLauncherService.LaunchUri(
                    new Uri($"https://hummingbird.me/{(AnimeMode ? "anime" : "manga")}/{Id}"));
            }
        }

        private async void NavigateDetails(IDetailsPageArgs args)
        {
            if (Settings.SelectedApiType == ApiType.Hummingbird)
                //recoms and review have mal id so we have to walk around thid
            {

            }
            ViewModelLocator.GeneralMain
                .Navigate(PageIndex.PageAnimeDetails,
                    new AnimeDetailsPageNavigationArgs(args.Id, args.Title, null, null,
                            new AnimeDetailsPageNavigationArgs(Id, Title, null, _animeItemReference)
                            {
                                Source = PageIndex.PageAnimeDetails,
                                RegisterBackNav = false,
                                AnimeMode = AnimeMode,
                                SourceTabIndex = DetailsPivotSelectedIndex
                            })
                        {
                            Source = PageIndex.PageAnimeDetails,
                            AnimeMode = args.Type == RelatedItemType.Anime,
                            SourceTabIndex = DetailsPivotSelectedIndex
                        });
        }

        /// <summary>
        ///     Launches update of all UI bound variables.
        /// </summary>
        /// <param name="callerId">Anime item id that calls this thing.</param>
        public void UpdateAnimeReferenceUiBindings(int callerId)
        {
            if (callerId != Id)
                return;

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();

            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => MyVolumesBind);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyScore);
            RaisePropertyChanged(() => MyScoreBind);
            RaisePropertyChanged(() => IsMyScoreSet);
            RaisePropertyChanged(() => MyStartDate);
            RaisePropertyChanged(() => MyEndDate);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => IsRewatchingButtonVisibility);
            RefreshEpisodesWatchedState();
        }


        public void UpdateScoreFlyoutChoices()
        {
            ScoreFlyoutChoices = Settings.SelectedApiType == ApiType.Mal
                ? new List<string>
                {
                    "10 - Masterpiece",
                    "9 - Great",
                    "8 - Very Good",
                    "7 - Good",
                    "6 - Fine",
                    "5 - Average",
                    "4 - Bad",
                    "3 - Very Bad",
                    "2 - Horrible",
                    "1 - Appalling"
                }
                : new List<string>
                {
                    "5 - Masterpiece",
                    "4.5 - Great",
                    "4 - Very Good",
                    "3.5 - Good",
                    "3 - Fine",
                    "2.5 - Average",
                    "2 - Bad",
                    "1.5 - Very Bad",
                    "1 - Horrible",
                    "0.5 - Appalling"
                };
        }







        #region MALPlus MAUI commands

        /// <summary>Pull-to-refresh equivalent in MAUI: re-fetch all data (force=true).</summary>
        public RelayCommand RefreshCommand => _refreshCommand
            ?? (_refreshCommand = new RelayCommand(async () =>
            {
                if (LoadingGlobal) return;
                try { RefreshData(); }
                catch (Exception ex) { CoreLog.Warn("AnimeDetails", "MALPLUS RefreshCommand failed: " + ex.Message); }
            }));
        private RelayCommand _refreshCommand;

        /// <summary>Open trailer in the MAUI in-app WebView overlay.</summary>
        public RelayCommand OpenTrailerCommand => _openTrailerCommand
            ?? (_openTrailerCommand = new RelayCommand(() =>
            {
                if (string.IsNullOrEmpty(TrailerUrl)) return;
                PlayVideoInApp(TrailerUrl);
            }));
        private RelayCommand _openTrailerCommand;

        /// <summary>More menu (â‹®) â€” opens a quick-action sheet mirroring v2's AnimeDetailsPageMoreFlyoutBuilder.
        /// The XAML code-behind (AnimeDetailsPage.xaml.cs) hooks this to the options sheet
        /// by subscribing to ShowMoreRequested; this command just fires the event.</summary>
        public event Action ShowMoreRequested;

        public RelayCommand ShowMoreCommand => _showMoreCommand
            ?? (_showMoreCommand = new RelayCommand(() =>
            {
                try { ShowMoreRequested?.Invoke(); }
                catch (Exception ex) { CoreLog.Warn("AnimeDetails", "MALPLUS ShowMore failed: " + ex.Message); }
            }));
        private RelayCommand _showMoreCommand;

        #endregion
    }
}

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
        public async Task InitAsync(AnimeDetailsPageNavigationArgs param, bool fakeDelay = true)
        {
            await _initGate.WaitAsync();
            try
            {
                await InitAsyncCore(param, fakeDelay);
            }
            finally
            {
                _initGate.Release();
            }
        }

        private async Task InitAsyncCore(AnimeDetailsPageNavigationArgs param, bool fakeDelay = true)
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            Initialized = false;
            LoadingGlobal = false;
            //wait for UI
            if (fakeDelay)
                await Task.Delay(5);
            ViewModelLocator.GeneralMain.IsCurrentStatusSelectable = true;


            //details reset - only for a DIFFERENT entry; back-nav to the same entry keeps loaded data
            var sameEntry = Id > 0 && Id == param.Id && AnimeMode == param.AnimeMode;
            if (!sameEntry)
            {
                _loadedDetails = _loadedEpisodes = _loadedReviews = _loadedRecomm = _loadedRelated = _loadedVideos = _loadedCharacters = false;
                DetailsAvailable = false;
                DetailedDataVisibility = false;
                NoRecommDataNoticeVisibility = false;
                LastAired = "";
                _timeTillNextAirCache = "";
                Synopsis = "";
                Type = "";
                Status = "";
                StartDate = "N/A";
                EndDate = "N/A";
                GeneralRank = "";
                GeneralPopularity = "";
                GeneralStudios = "";
                GeneralFavorites = "";
                GeneralMembers = "";
                GeneralSeason = "";
                TrailerUrl = "";
                _rankNumber = 0;
                _popularityNumber = 0;
                _membersNumber = 0;
                _favoritesNumber = 0;
                ProducersText = "";
                StreamingText = "";
                MoreInfoText = "";
                _moreInfoExpandedFlag = false;
                GenreChips.Clear();
                StudioChips.Clear();
                LinkChips.Clear();
                AltTitleRows.Clear();
                DetailsRows.Clear();
                UserDateRows.Clear();
                MalStatRows.Clear();
                _authorDetails = new List<AuthorInfo>();
                _mangaAuthorsLoaded = false;
                _loadingMangaAuthors = false;
                MangaAuthors.Clear();
                RaisePropertyChanged(() => HasMangaAuthors);
                RaisePropertyChanged(() => StaffTabTitle);
                RaisePropertyChanged(() => LoadingMangaAuthors);
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
                RaisePropertyChanged(() => UserDatesVisible);
                RaisePropertyChanged(() => StudiosSectionTitle);
                _imgUrl = "";
                _detailImage = "";
                _broadcast = "";
                _synonyms.Clear();
                Episodes.Clear();
                Recommendations.ReplaceRange(Array.Empty<DirectRecommendationData>());
                RelatedAnime.Clear();
                DetailsPivotSelectedIndex = 0;
                RaisePropertyChanged(() => LastAired);
                RaisePropertyChanged(() => LastAiredValue);
                RaisePropertyChanged(() => Synopsis);
                RaisePropertyChanged(() => Type);
                RaisePropertyChanged(() => ShowHeroEpisodesChip);
                RaisePropertyChanged(() => HeroEpisodesChipBind);
                RaisePropertyChanged(() => Status);
                RaisePropertyChanged(() => StartDate);
                RaisePropertyChanged(() => EndDate);
                RaisePropertyChanged(() => GeneralRank);
                RaisePropertyChanged(() => GeneralPopularity);
                RaisePropertyChanged(() => GeneralStudios);
                RaisePropertyChanged(() => GeneralFavorites);
                RaisePropertyChanged(() => GeneralMembers);
RaisePropertyChanged(() => GeneralSeason);
            RaisePropertyChanged(() => ProducersText);
            RaisePropertyChanged(() => ProducersVisible);
            RaisePropertyChanged(() => StreamingText);
            RaisePropertyChanged(() => MoreInfoText);
            RaisePropertyChanged(() => MoreInfoFullText);
            RaisePropertyChanged(() => MoreInfoExpanded);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
            RaisePropertyChanged(() => MoreInfoToggleVisible);
            RaisePropertyChanged(() => MoreInfoVisible);
            RaisePropertyChanged(() => MoreInfoHasMore);
            RaisePropertyChanged(() => LinksVisible);
            RaisePropertyChanged(() => AltTitlesVisible);
            RaisePropertyChanged(() => GenresVisible);
            // HasTrailer is what the button binds to, not TrailerUrl, so announcing TrailerUrl
            // alone leaves IsVisible stuck at whatever it evaluated to when the page attached.
            RaisePropertyChanged(() => HasTrailer);
            RaisePropertyChanged(() => TrailerUrl);
            RaisePropertyChanged(() => DetailImage);
            }
            var t1Reset = t0.ElapsedMilliseconds;

            var heroSyncBefore = _timeTillNextAirCache;
            //basic init assignment
            _animeItemReference = param.AnimeItem;
            if (_animeItemReference is AnimeItemViewModel immediateAuth && immediateAuth.Auth)
            {
                MyDetailsVisibility = true;
                AddAnimeVisibility = false;
                PopulateStartEndDates();
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => MyEpisodesBind);
                RaisePropertyChanged(() => MyEpisodesStepperBind);
                RaisePropertyChanged(() => MyStartDate);
                RaisePropertyChanged(() => MyEndDate);
                RaisePropertyChanged(() => RewatchCount);
                RaisePropertyChanged(() => IsRewatching);
                UpdateUserDatesInDetailsRows();
            }
            // Pre-populate hero from grid item for instant visual feedback (like v2)
            if (param.AnimeItem is AnimeItemViewModel heroVm && !string.IsNullOrEmpty(heroVm.ImgUrl))
            {
                _imgUrl = MalImageUrl.Normalize(heroVm.ImgUrl);
                DetailImage = _imgUrl;
                RaisePropertyChanged(() => DetailImage);
                RaisePropertyChanged(() => Title);
            }
            EnsureAirItemSubscription();
            // force sync from itemVm (already seeded from provider/episodes) instead of computing stale fallback
            if (_animeItemReference is AnimeItemViewModel itemVm)
            {
                _timeTillNextAirCache = itemVm.TimeTillNextAirCache;
            }
            RaisePropertyChanged(() => TimeTillNextAir);
            AnimeMode = param.AnimeMode;
            Id = param.Id;
            Title = param.Title;
            if (Settings.SelectedApiType == ApiType.Mal)
                MalId = Id;
            else
                MalId = -1; //we will find this thing later

            //is manga stuff visibile
            if (AnimeMode)
            {
                MyVolumesVisibility = false;
                HiddenPivotItemIndex = -1;
            }
            else
            {
                MyVolumesVisibility = true;
                HiddenPivotItemIndex = 1;
            }
            //Add/Rem
            IsRemoveAnimeButtonEnabled = false;
            IsAddAnimeButtonEnabled = false;
            //favs
            IsFavourite = FavouritesManager.IsFavourite(AnimeMode ? FavouriteType.Anime : FavouriteType.Manga,
                Id.ToString());
            //staff - only wipe for a DIFFERENT entry; back-nav to the same entry keeps
            //the already-loaded data so the Characters/Staff tabs don't go blank.
            if (!sameEntry)
            {
                CharactersGridVisibility = MangaCharacterGridVisibility = false;
                LoadCharactersButtonVisibility = true;
                AnimeStaffData = null;
                MangaCharacterData = null;
            }
            //so there will be no floting start/end dates
            MyDetailsVisibility = false;
            StartDateValid = false;
            EndDateValid = false;

            if (AnimeMode)
            {
                Status1Label = "Watching";
                Status5Label = "Plan to watch";
                WatchedEpsLabel = "EPISODES";
                UpdateEpsUpperLabel = "EPISODES";
                if (_animeItemReference is AnimeItemViewModel vm)
                {
                    if (!vm.Auth || !vm.Airing || vm.AllEpisodes <= 0)
                    {
                        AiringNotificationsButtonVisibility = AreAirNotificationsEnabled = false;
                    }
                    else
                    {
                        AiringNotificationsButtonVisibility = true;
                        AreAirNotificationsEnabled = _airingNotificationsAdapter.AreNotificationRegistered(Id.ToString());
                    }
                }
                else
                    AiringNotificationsButtonVisibility = AreAirNotificationsEnabled = false;
            }
            else
            {
                Status1Label = "Reading";
                Status5Label = "Plan to read";
                WatchedEpsLabel = "Read\nchapters";
                UpdateEpsUpperLabel = "Read\nchapters";
                LoadCharactersButtonVisibility = false;
                AiringNotificationsButtonVisibility = false;
            }

            if (_animeItemReference == null || _animeItemReference is AnimeSearchItemViewModel ||
                (_animeItemReference is AnimeItemViewModel && !(_animeItemReference as AnimeItemViewModel).Auth))
                //if we are from search or from unauthenticated item let's look for proper abstraction
            {
                var possibleRef =
                    await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(param.Id, AnimeMode);
                if (possibleRef == null) // else we don't have this item
                {
                    AddAnimeVisibility = true;
                    MyDetailsVisibility = false;
                }
                else
                    _animeItemReference = possibleRef;
                EnsureAirItemSubscription();
            } // else we already have it
            var t2AuthRef = t0.ElapsedMilliseconds;

            if ((_animeItemReference as AnimeItemViewModel)?.Auth ?? false)
            {
                //we have item on the list , so there's valid data here
                MyDetailsVisibility = true;
                AddAnimeVisibility = false;
                IsRemoveAnimeButtonEnabled = true;
                IsAddAnimeButtonEnabled = false;
                PopulateStartEndDates();
                //tags
                if (Settings.SelectedApiType == ApiType.Mal)
                {
                    var tags = string.IsNullOrEmpty(_animeItemReference.Notes)
                        ? new List<string>()
                        : _animeItemReference.Notes.Contains(",")
                            ? _animeItemReference.Notes.Split(new[] {','}, StringSplitOptions.RemoveEmptyEntries)
                                .ToList()
                            : new List<string> {_animeItemReference.Notes};
                    var collection = new ObservableCollection<string>(tags);
                    MyTags = collection;
                }
                UpdateAnimeReferenceUiBindings(param.Id);
            }
            else
            {
                IsRemoveAnimeButtonEnabled = false;
                IsAddAnimeButtonEnabled = true;
                MyTags = new ObservableCollection<string>();
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
            }

            switch (param.Source)
            {
                case PageIndex.PageSearch:
                case PageIndex.PageMangaSearch:
                    await FetchData(false, param.Source, !sameEntry);
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageAnimeList:
                case PageIndex.PageMangaList:
                case PageIndex.PageProfile:
                case PageIndex.PageHistory:
                case PageIndex.PageArticles:
                case PageIndex.PageForumIndex:
                case PageIndex.PageStaffDetails:
                case PageIndex.PageCharacterDetails:
                case PageIndex.PageCalendar:
                case PageIndex.PagePopularVideos:
                case PageIndex.PageListComparison:
                case PageIndex.PageClubDetails:
                case PageIndex.PageSearchEverywhere:
                case PageIndex.PageDiscover:
                    await FetchData(false, param.Source, !sameEntry);
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    if (ViewModelLocator.Mobile || (!ViewModelLocator.Mobile && param.Source != PageIndex.PageProfile && param.Source != PageIndex.PageClubDetails))
                        ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageAnimeDetails:
                    await FetchData(false, param.Source, clearEnrichment: !sameEntry);
                    if (param.RegisterBackNav) //we are already going back
                    {
                        ViewModelLocator.NavMgr.RegisterBackNav(param.PrevPageSetup as AnimeDetailsPageNavigationArgs);
                    }
                    break;
                case PageIndex.PageRecomendations:
                    if (param.AnimeElement != null)
                    {
                        ExtractData(param.AnimeElement, !sameEntry);
                    }
                    else
                    {
                        await FetchData(false, param.Source, clearEnrichment: !sameEntry);
                    }

                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageNotificationHub:
                case PageIndex.PageFeeds:
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    await FetchData(false, param.Source, !sameEntry);
                    break;
            }

            PrevArgs = param;
            PrevArgs.RegisterBackNav = false;
            PrevArgs.Source = PageIndex.PageAnimeDetails;

            Initialized = true;

            var totalMs = t0.ElapsedMilliseconds;
            if (t1Reset > 80 || t2AuthRef - t1Reset > 80 || totalMs - t2AuthRef > 80)
                CoreLog.Warn("Perf", $"details-init-vm reset={t1Reset}ms authRef={t2AuthRef - t1Reset}ms fetch={totalMs - t2AuthRef}ms total={totalMs}ms id={Id}");
        }
    }
}

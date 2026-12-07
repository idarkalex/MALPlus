using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels.Interfaces;
using AnimeType = MALPlus.Models.Enums.AnimeType;
using MangaType = MALPlus.Models.Enums.MangaType;

namespace MALPlus.XShared.ViewModels.Main
{
    public partial class AnimeListViewModel
    {
        #region StatusRelatedStuff

        private void UpdateUpperStatus()
        {
            var page = ViewModelLocator.GeneralMain;

            if(page.CurrentMainPageKind != PageIndex.PageAnimeList) //we are in async void domain so we somethimes have to skip this
                return;

            if (WorkMode != AnimeListWorkModes.SeasonalAnime)
                if (WorkMode == AnimeListWorkModes.TopAnime)
                    page.CurrentStatus = $"Top {TopAnimeWorkMode} - {Utils.Utilities.StatusToString((int)GetDesiredStatus(), WorkMode == AnimeListWorkModes.Manga)}";
                else if (WorkMode == AnimeListWorkModes.TopManga)
                    page.CurrentStatus = $"Top {(MangaTopWorkMode == MangaTopType.All ? "Manga" : MangaTopWorkMode.ToString())} - {Utils.Utilities.StatusToString((int)GetDesiredStatus(), WorkMode == AnimeListWorkModes.Manga)}";
                else if (WorkMode == AnimeListWorkModes.MangaAdapted)
                    page.CurrentStatus = $"Adapted to anime - {AnimeAdaptedToAnimeQuery.ToDisplayName(MangaAdaptedWorkMode)}";
                else if (WorkMode == AnimeListWorkModes.AnimeByStudio)
                    page.CurrentStatus = $"Studio - {Studio.GetDescription()}"; //Page 1 - {CurrentPage}
                else if (WorkMode == AnimeListWorkModes.AnimeByGenre)
                    page.CurrentStatus = $"Genre - {Genre.GetDescription()}"; //Page 1 - {CurrentPage}
                else if (!string.IsNullOrWhiteSpace(ListSource))
                    page.CurrentStatus = $"{ListSource} - {Utils.Utilities.StatusToString((int)GetDesiredStatus(), WorkMode == AnimeListWorkModes.Manga)}";
                else
                    page.CurrentStatus = $"{(WorkMode == AnimeListWorkModes.Anime ? "Anime list" : "Manga list")}";
            else
                page.CurrentStatus = $"{CurrentSeason?.Name} - {Utils.Utilities.StatusToString((int)GetDesiredStatus(), WorkMode == AnimeListWorkModes.Manga)}";


            if (WorkMode == AnimeListWorkModes.Anime || WorkMode == AnimeListWorkModes.Manga || WorkMode == AnimeListWorkModes.SeasonalAnime || WorkMode == AnimeListWorkModes.AnimeByGenre || WorkMode == AnimeListWorkModes.AnimeByStudio)
                page.CurrentStatusSub = SortOption != SortOptions.SortWatched ? SortOption.GetDescription() : Sort3Label;
            else
                page.CurrentStatusSub = "";
        }

        public static AnimeStatus StatusFromIndex(int index)
        {
            var value = index + 1;
            return (AnimeStatus)(value == 0 ? 1 : value == 5 || value == 6 ? value + 1 : value);
        }

        public AnimeStatus GetDesiredStatus()
        {
            return StatusFromIndex(StatusSelectorSelectedIndex);
        }

        private void SetDisplayMode(AnimeStatus val)
        {
            if (_manuallySelectedViewMode == null)
            {
                switch (val)
                {
                    case AnimeStatus.Watching:
                        DisplayMode = Settings.WatchingDisplayMode;
                        break;
                    case AnimeStatus.Completed:
                        DisplayMode = Settings.CompletedDisplayMode;
                        break;
                    case AnimeStatus.OnHold:
                        DisplayMode = Settings.OnHoldDisplayMode;
                        break;
                    case AnimeStatus.Dropped:
                        DisplayMode = Settings.DroppedDisplayMode;
                        break;
                    case AnimeStatus.PlanToWatch:
                        DisplayMode = Settings.PlannedDisplayMode;
                        break;
                    case AnimeStatus.AllOrAiring:
                        DisplayMode = Settings.AllDisplayMode;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(val), val, null);
                }
                RaisePropertyChanged(() => DisplayMode);
            }
        }

        private void SetDesiredStatus(int? value)
        {
            var setDisp = value == null;
            if (value == null &&
                (WorkMode == AnimeListWorkModes.SeasonalAnime || WorkMode == AnimeListWorkModes.AnimeByGenre ||
                 WorkMode == AnimeListWorkModes.AnimeByStudio || WorkMode == AnimeListWorkModes.TopAnime ||
                 WorkMode == AnimeListWorkModes.TopManga || WorkMode == AnimeListWorkModes.MangaAdapted))
                value = (int) AnimeStatus.AllOrAiring;

            value = value ??
                    (WorkMode == AnimeListWorkModes.Manga ? Settings.DefaultMangaFilter : Settings.DefaultAnimeFilter);
            if (setDisp)
                SetDisplayMode((AnimeStatus) value);

            value = value == 6 || value == 7 ? value - 1 : value;
            value--;
            _initializing = true;
            StatusSelectorSelectedIndex = (int) value;
            _initializing = false;
        }

        #endregion

        #region AllItemLoading

        private bool _loadingAllDetailsVisibility;
        private int _allItemsToLoad;
        private int _itemsLoaded;
        private ICommand _cancelLoadingAllItemsCommand;
        private ICommand _loadAllItemsDetailsCommand;

        public bool LoadingAllDetailsVisibility
        {
            get { return _loadingAllDetailsVisibility; }
            set
            {
                _loadingAllDetailsVisibility = value;
                RaisePropertyChanged(() => LoadingAllDetailsVisibility);
            }
        }

        public int AllItemsToLoad
        {
            get { return _allItemsToLoad; }
            set
            {
                _allItemsToLoad = value;
                RaisePropertyChanged(() => AllItemsToLoad);
            }
        }

        public int ItemsLoaded
        {
            get { return _itemsLoaded; }
            set
            {
                _itemsLoaded = value;
                RaisePropertyChanged(() => ItemsLoaded);
                RaisePropertyChanged(() => LoadingItemsStatus);
            }
        }

        public string LoadingItemsStatus => $"{ItemsLoaded}/{AllItemsToLoad}";

        public ICommand CancelLoadingAllItemsCommand
            => _cancelLoadingAllItemsCommand ?? (_cancelLoadingAllItemsCommand = new RelayCommand(() => _cancelLoadingAllItems = true));

        public ICommand LoadAllItemsDetailsCommand
            => _loadAllItemsDetailsCommand ?? (_loadAllItemsDetailsCommand = new RelayCommand(LoadAllItemsDetails));

        public bool IsMangaWorkMode => WorkMode == AnimeListWorkModes.Manga || WorkMode == AnimeListWorkModes.TopManga;

        private bool _cancelLoadingAllItems;
        private bool _wasPreviousQuery;

        private async void LoadAllItemsDetails()
        {
            var idsToFetch = new List<AnimeItemAbstraction>();
            foreach (var animeItemViewModel in _animeItemsSet.Concat(AnimeItems.Select(model => model.ParentAbstraction)))
            {
                if (!animeItemViewModel.LoadedVolatile)
                    idsToFetch.Add(animeItemViewModel);
            }


            if (idsToFetch.Count > 0)
            {
                ItemsLoaded = 0;
                LoadingAllDetailsVisibility = true;
                AllItemsToLoad = idsToFetch.Count;
                foreach (var abstraction in idsToFetch)
                {
                    if (_cancelLoadingAllItems)
                    {
                        _cancelLoadingAllItems = false;
                        break;
                    }

                    try
                    {
                        var data =
                            await
                                new AnimeGeneralDetailsQuery().GetAnimeDetails(false, abstraction.Id.ToString(),
                                    abstraction.Title, true);

                        DataCache.RegisterVolatileData(abstraction.Id, new VolatileDataCache
                        {
                            GlobalScore = data.GlobalScore,
                            AirStartDate =
                                data.StartDate == AnimeItemViewModel.InvalidStartEndDate ? null : data.StartDate
                        });
                        if (!abstraction.LoadedVolatile)
                        {
                            if (abstraction.TryRetrieveVolatileData())
                            {
                                if(abstraction.LoadedModel)
                                    abstraction.ViewModel.UpdateVolatileDataBindings();
                            }
                        }
                        ItemsLoaded++;
                    }
                    catch (Exception)
                    {
                        //searching for crash source
                    }
                }
                LoadingAllDetailsVisibility = false;
            }
        }

        #endregion
    }
}

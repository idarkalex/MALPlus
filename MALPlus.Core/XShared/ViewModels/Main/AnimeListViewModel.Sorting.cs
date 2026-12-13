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
        /// <summary>
        ///     Sets provided sort mode or takes one from settings
        /// </summary>
        /// <param name="option"></param>
        public void SetSortOrder(SortOptions? option)
        {
            if (option == null)
            {
                if (Settings.IndividualSortPerList && (WorkMode == AnimeListWorkModes.Anime || WorkMode == AnimeListWorkModes.Manga))
                {
                    var isManga = WorkMode == AnimeListWorkModes.Manga;
                    var st = GetDesiredStatus();
                    if (Settings.TryGetPerListSort(isManga, st, out var opt, out var desc))
                    {
                        _sortDescending = desc;
                        SortOption = opt;
                        SortingSettingChanged?.Invoke(opt, desc);
                        return;
                    }
                }

                var saved = WorkMode == AnimeListWorkModes.Manga ? Settings.MangaSortOrder : Settings.AnimeSortOrder;
                if (WorkMode == AnimeListWorkModes.SeasonalAnime)
                    option = SortOptions.SortScore;
                else if (WorkMode == AnimeListWorkModes.TopAnime || WorkMode == AnimeListWorkModes.TopManga || WorkMode == AnimeListWorkModes.MangaAdapted)
                {
                    // Tops are ranked by score: highest community score first
                    // (the AutoDescending block below also forces descending).
                    option = SortOptions.SortGlobalScore;
                    _sortDescending = true;
                }
                else
                    option = saved;
            }
            if (Settings.AutoDescendingSorting && option != null)
            {
                switch (option)
                {
                    case SortOptions.SortTitle:
                        _sortDescending = false;
                        break;
                    case SortOptions.SortScore:
                    case SortOptions.SortGlobalScore:
                        _sortDescending = true;
                        break;
                    case SortOptions.SortWatched:
                        _sortDescending = WorkMode == AnimeListWorkModes.Anime || WorkMode == AnimeListWorkModes.Manga;
                        break;
                    case SortOptions.SortAirDay:
                        _sortDescending = true;
                        break;
                    case SortOptions.SortLastWatched:
                        _sortDescending = true;
                        break;
                    case SortOptions.SortStartDate:
                        _sortDescending = false;
                        break;
                    case SortOptions.SortEndDate:
                        _sortDescending = true;
                        break;
                    case SortOptions.SortNothing:
                        break;
                    case SortOptions.SortSeason:
                        _sortDescending = true;
                        break;
                    case SortOptions.SortPriority:
                        _sortDescending = true;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
                SortingSettingChanged?.Invoke(option.Value,_sortDescending);
            }
            SortOption = option.Value;
        }

        private void SetDefaults(int? statusOverride = null, SortOptions? sortOverride = null, bool? sortDescOverride = null)
        {
            if (sortOverride.HasValue)
            {
                SortOption = sortOverride.Value;
                if (sortDescOverride.HasValue)
                    SortDescending = sortDescOverride.Value;
                else if (Settings.AutoDescendingSorting)
                    SortDescending = ResolveDefaultSortDescending(sortOverride.Value, WorkMode == AnimeListWorkModes.Manga);
            }
            else
            {
                SetSortOrder(null);
                if (!Settings.AutoDescendingSorting && !Settings.IndividualSortPerList)
                    SortDescending = WorkMode == AnimeListWorkModes.Manga
                        ? Settings.IsMangaSortDescending
                        : Settings.IsSortDescending;
            }

            if (statusOverride == null)
                SetDesiredStatus(null);
            else
                StatusSelectorSelectedIndex = statusOverride.Value;
        }

        public static SortOptions ResolveDefaultSortOrder(bool manga)
        {
            return manga ? Settings.MangaSortOrder : Settings.AnimeSortOrder;
        }

        public static bool ResolveDefaultSortDescending(SortOptions option, bool manga)
        {
            if (Settings.AutoDescendingSorting)
            {
                switch (option)
                {
                    case SortOptions.SortTitle:
                        return false;
                    case SortOptions.SortScore:
                    case SortOptions.SortGlobalScore:
                    case SortOptions.SortWatched:
                    case SortOptions.SortAirDay:
                    case SortOptions.SortLastWatched:
                    case SortOptions.SortEndDate:
                    case SortOptions.SortSeason:
                    case SortOptions.SortPriority:
                        return true;
                    case SortOptions.SortStartDate:
                    case SortOptions.SortNothing:
                    default:
                        return false;
                }
            }

            return manga ? Settings.IsMangaSortDescending : Settings.IsSortDescending;
        }

        private static bool IsValidDate(string date)
            => !string.IsNullOrEmpty(date) && date != AnimeItemViewModel.InvalidStartEndDate && !date.StartsWith("0000");

        public static IEnumerable<AnimeItemAbstraction> ApplySorting(
            IEnumerable<AnimeItemAbstraction> items,
            SortOptions sortOption,
            bool sortDescending,
            AnimeListWorkModes workMode)
        {
            switch (sortOption)
            {
                case SortOptions.SortTitle:
                    items = sortDescending
                        ? items.OrderByDescending(item => item.Title ?? string.Empty)
                        : items.OrderBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortScore:
                    if (workMode == AnimeListWorkModes.SeasonalAnime)
                    {
                        // Seasonal anime: sort by community score (GlobalScore)
                        items = sortDescending
                            ? items.OrderByDescending(item => item.GlobalScore > 0 ? 1 : 0)
                                   .ThenByDescending(item => item.GlobalScore)
                                   .ThenBy(item => item.Title ?? string.Empty)
                            : items.OrderByDescending(item => item.GlobalScore > 0 ? 1 : 0)
                                   .ThenBy(item => item.GlobalScore)
                                   .ThenBy(item => item.Title ?? string.Empty);
                    }
                    else
                    {
                        // Personal score: rated items (> 0) first, unrated (0) ALWAYS at the end in both directions.
                        items = sortDescending
                            ? items.OrderByDescending(item => item.MyScore > 0 ? 1 : 0)
                                   .ThenByDescending(item => item.MyScore)
                                   .ThenBy(item => item.Title ?? string.Empty)
                            : items.OrderByDescending(item => item.MyScore > 0 ? 1 : 0)
                                   .ThenBy(item => item.MyScore)
                                   .ThenBy(item => item.Title ?? string.Empty);
                    }
                    break;
                case SortOptions.SortGlobalScore:
                    // Community score: rated items (> 0) first, unrated (<= 0) ALWAYS at the end in both directions.
                    items = sortDescending
                        ? items.OrderByDescending(item => item.GlobalScore > 0 ? 1 : 0)
                               .ThenByDescending(item => item.GlobalScore)
                               .ThenBy(item => item.Title ?? string.Empty)
                        : items.OrderByDescending(item => item.GlobalScore > 0 ? 1 : 0)
                               .ThenBy(item => item.GlobalScore)
                               .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortWatched:
                    // The Top panels label this sort "Index": it must order by
                    // the ranking index, not by episodes/title (which read as
                    // alphabetical with the rank chips jumping all over).
                    if (workMode == AnimeListWorkModes.SeasonalAnime || workMode == AnimeListWorkModes.AnimeByStudio || workMode == AnimeListWorkModes.AnimeByGenre || workMode == AnimeListWorkModes.TopAnime || workMode == AnimeListWorkModes.TopManga || workMode == AnimeListWorkModes.MangaAdapted)
                        items = items.OrderBy(item => item.Index);
                    else
                        items = sortDescending
                            ? items.OrderByDescending(item => item.MyEpisodes)
                                   .ThenBy(item => item.Title ?? string.Empty)
                            : items.OrderBy(item => item.MyEpisodes)
                                   .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortLastWatched:
                    items = sortDescending
                        ? items.OrderByDescending(abstraction => abstraction.LastWatched)
                               .ThenBy(item => item.Title ?? string.Empty)
                        : items.OrderBy(abstraction => abstraction.LastWatched)
                               .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortPriority:
                    items = sortDescending
                        ? items.OrderByDescending(abstraction => abstraction.Priority)
                               .ThenBy(item => item.Title ?? string.Empty)
                        : items.OrderBy(abstraction => abstraction.Priority)
                               .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortNothing:
                    break;
                case SortOptions.SortAirDay:
                    var today = (int)DateTime.Now.DayOfWeek;
                    today++;
                    var nonAiringItems = items.Where(abstraction => abstraction.AirDay == -1);
                    var airingItems = items.Where(abstraction => abstraction.AirDay != -1);
                    var airingAfterToday = airingItems.Where(abstraction => abstraction.AirDay >= today);
                    var airingBeforeToday = airingItems.Where(abstraction => abstraction.AirDay < today);
                    if (sortDescending)
                        items =
                            airingAfterToday.OrderByDescending(abstraction => today - abstraction.AirDay)
                                .Concat(
                                    airingBeforeToday.OrderByDescending(
                                            abstraction => today - abstraction.AirDay)
                                        .Concat(nonAiringItems));
                    else
                        items =
                            airingBeforeToday.OrderBy(abstraction => today - abstraction.AirDay)
                                .Concat(
                                    airingAfterToday.OrderBy(abstraction => today - abstraction.AirDay)
                                        .Concat(nonAiringItems));
                    break;
                case SortOptions.SortStartDate:
                    items = sortDescending
                        ? items.OrderByDescending(item => IsValidDate(item.MyStartDate) ? 1 : 0)
                               .ThenByDescending(item => item.MyStartDate)
                               .ThenBy(item => item.Title ?? string.Empty)
                        : items.OrderByDescending(item => IsValidDate(item.MyStartDate) ? 1 : 0)
                               .ThenBy(item => item.MyStartDate)
                               .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortEndDate:
                    items = sortDescending
                        ? items.OrderByDescending(item => IsValidDate(item.MyEndDate) ? 1 : 0)
                               .ThenByDescending(item => item.MyEndDate)
                               .ThenBy(item => item.Title ?? string.Empty)
                        : items.OrderByDescending(item => IsValidDate(item.MyEndDate) ? 1 : 0)
                               .ThenBy(item => item.MyEndDate)
                               .ThenBy(item => item.Title ?? string.Empty);
                    break;
                case SortOptions.SortSeason:
                    var itemsWithStartDate = new List<AnimeItemAbstraction>();
                    var itemsWithoutStartDate = new List<AnimeItemAbstraction>();
                    foreach (var item in items)
                    {
                        if (string.IsNullOrEmpty(item.AirStartDate))
                        {
                            itemsWithoutStartDate.Add(item);
                        }
                        else
                        {
                            itemsWithStartDate.Add(item);
                        }
                    }
                    if (sortDescending)
                    {
                        try
                        {
                            itemsWithStartDate =
                                itemsWithStartDate.OrderByDescending(
                                        item => int.Parse(item.AirStartDate.Substring(0, 4)))
                                    .ThenByDescending(item => Utils.Utilities.DateToSeason(item.AirStartDate))
                                    .ThenBy(item => item.Title ?? string.Empty)
                                    .ToList();
                            items = itemsWithStartDate.Concat(itemsWithoutStartDate.OrderBy(item => item.Title ?? string.Empty));
                        }
                        catch
                        {
                            items = itemsWithStartDate.Concat(itemsWithoutStartDate.OrderBy(item => item.Title ?? string.Empty));
                        }
                    }
                    else
                    {
                        try
                        {
                            itemsWithStartDate =
                                itemsWithStartDate.OrderBy(
                                        item => int.Parse(item.AirStartDate.Substring(0, 4)))
                                    .ThenBy(item => Utils.Utilities.DateToSeason(item.AirStartDate))
                                    .ThenBy(item => item.Title ?? string.Empty)
                                    .ToList();
                            items = itemsWithStartDate.Concat(itemsWithoutStartDate.OrderBy(item => item.Title ?? string.Empty));
                        }
                        catch
                        {
                            items = itemsWithStartDate.Concat(itemsWithoutStartDate.OrderBy(item => item.Title ?? string.Empty));
                        }
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(sortOption), sortOption, null);
            }

            if (sortDescending && sortOption != SortOptions.SortAirDay && sortOption != SortOptions.SortSeason
                && sortOption != SortOptions.SortScore && sortOption != SortOptions.SortGlobalScore
                && sortOption != SortOptions.SortTitle && sortOption != SortOptions.SortWatched
                && sortOption != SortOptions.SortLastWatched && sortOption != SortOptions.SortPriority
                && sortOption != SortOptions.SortStartDate && sortOption != SortOptions.SortEndDate
                && workMode != AnimeListWorkModes.SeasonalAnime)
                items = items.Reverse();

            return items;
        }
    }
}

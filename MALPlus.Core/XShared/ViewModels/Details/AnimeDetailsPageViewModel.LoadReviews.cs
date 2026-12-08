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
        public Task LoadReviews(bool force = false)
        {
            if (_loadedReviews && !force && Reviews.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadReviews), async () =>
            {
                LoadingReviews = true;
                try
                {
                    Reviews.Clear();
                    var revs = new List<AnimeReviewData>();
                    await Task.Run(async () => revs = await new AnimeReviewsQuery(MalId, AnimeMode).GetAnimeReviews(force));
                    if (revs == null)
                    {
                        NoReviewsDataNoticeVisibility = true;
                        return;
                    }

                    _loadedReviews = true;
                    Reviews.ReplaceRange(revs);
                    NoReviewsDataNoticeVisibility = Reviews.Count <= 0;
                }
                catch (Exception)
                {
                }
                finally
                {
                    LoadingReviews = false;
                }
            });
        }

        /// <summary>
        ///     Ceiling on the Related grid. The query does not cap anything: Tenrai returns the relation
        ///     groups flattened, 94 for One Piece, and the dedupe by (type, id) keeps all of them
        ///     because no pair repeats. This used to be 30, which silently threw away everything past
        ///     the first page and with it most of Other, Side Story and Summary. The page shows a
        ///     chunk at a time and grows through the more button up to its own cap of 100, so this only
        ///     has to stay at or above that rather than try to be the limiter.
        /// </summary>
        private const int MaxRelatedEntries = 100;

        private string ComputeAirCountdown(int id)
        {
            if (id <= 0)
                return "";
            try
            {
                var status = DataCache.TryRetrieveDataForId(id, out var volatileData)
                    ? volatileData.LastKnownStatus
                    : null;
                return AnimeItemViewModel.ResolveAirCountdown(id, status);
            }
            catch (Exception)
            {
                // best-effort countdown
                return "";
            }
        }

        public Task LoadRecommendations(bool force = false)
        {
            if (_loadedRecomm && !force && Recommendations.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadRecommendations), async () =>
            {
                LoadingRecommendations = true;
                NoRecommDataNoticeVisibility = false;
                try
                {
                    var hadData = Recommendations.Any();
                    var recomm = new List<DirectRecommendationData>();
                    var fetch = Task.Run(
                        async () =>
                            recomm =
                                await new AnimeDirectRecommendationsQuery(MalId, AnimeMode)
                                    .GetDirectRecommendations(force));
                    // Hard bound: never let a hanging MAL/Tenrai network call leave the spinner stuck forever.
                    var done = await Task.WhenAny(fetch, Task.Delay(TimeSpan.FromSeconds(15)));
                    if (done != fetch)
                    {
                        NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                        return;
                    }

                    await fetch;
                    if (recomm == null)
                    {
                        NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                        return;
                    }

                    if (recomm.Count > 30)
                        recomm = recomm.Take(30).ToList();

                    if (recomm.Count == 0 && hadData && !force)
                    {
                        _loadedRecomm = true;
                        NoRecommDataNoticeVisibility = false;
                        return;
                    }

                    // Pre-index library items once for O(1) matching instead of O(N*M) linear scans
                    var animeLib = _animeLibraryDataStorage?.AllLoadedAuthAnimeItems;
                    Dictionary<int, AnimeItemAbstraction> animeLookup = null;
                    if (animeLib != null)
                    {
                        animeLookup = new Dictionary<int, AnimeItemAbstraction>(animeLib.Count * 2);
                        foreach (var a in animeLib)
                        {
                            if (!a.RepresentsAnime) continue;
                            if (a.MalId > 0) animeLookup[a.MalId] = a;
                            if (a.Id > 0) animeLookup[a.Id] = a;
                        }
                    }
                    var mangaLib = _animeLibraryDataStorage?.AllLoadedAuthMangaItems;
                    Dictionary<int, AnimeItemAbstraction> mangaLookup = null;
                    if (mangaLib != null)
                    {
                        mangaLookup = new Dictionary<int, AnimeItemAbstraction>(mangaLib.Count * 2);
                        foreach (var m in mangaLib)
                        {
                            if (m.RepresentsAnime) continue;
                            if (m.MalId > 0) mangaLookup[m.MalId] = m;
                            if (m.Id > 0) mangaLookup[m.Id] = m;
                        }
                    }

                    var recommIndex = 0;
                    foreach (var item in recomm)
                    {
                        recommIndex++;
                        item.AirDayTillBind = ComputeAirCountdown(item.Id);
                        var isAnimeItem = item.Type == RelatedItemType.Anime || (item.Type != RelatedItemType.Manga && AnimeMode);
                        AnimeItemAbstraction libraryMatch = null;
                        if (isAnimeItem)
                            animeLookup?.TryGetValue(item.Id, out libraryMatch);
                        else
                            mangaLookup?.TryGetValue(item.Id, out libraryMatch);

                        var libraryViewModel = libraryMatch?.ViewModel;
                        item.IsOnMyList = libraryMatch != null;
                        item.MyEpisodesForBadge = libraryMatch?.MyEpisodes ?? 0;
                        item.MyStatusForBadge = item.IsOnMyList
                            ? libraryViewModel?.MyStatusBindShort
                            : string.Empty;

                        if (libraryViewModel != null)
                        {
                            if (string.IsNullOrEmpty(item.ScoreTag) && !string.IsNullOrEmpty(libraryViewModel.CardScore))
                                item.ScoreTag = libraryViewModel.CardScore;
                            if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(libraryViewModel.SeasonTag))
                                item.SeasonTag = libraryViewModel.SeasonTag;
                            if (!string.IsNullOrEmpty(libraryViewModel.BottomAirTag))
                                item.BottomAirTag = libraryViewModel.BottomAirTag;
                        }
                        else
                        {
                            if (DataCache.TryRetrieveDataForId(item.Id, out var vd))
                            {
                                if (string.IsNullOrEmpty(item.ScoreTag) && vd.GlobalScore > 0)
                                    item.ScoreTag = vd.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

                                if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(vd.AirStartDate))
                                {
                                    var s = Utils.Utilities.SeasonToCapitalLetterWithYear(vd.AirStartDate);
                                    if (!string.IsNullOrEmpty(s) && s != "N/A")
                                        item.SeasonTag = s;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(item.BottomAirTag))
                        {
                            var air = AnimeItemViewModel.ResolveAirCountdown(item.Id, null);
                            item.BottomAirTag = !string.IsNullOrEmpty(air) ? air : item.AirDayTillBind;
                        }

                        // Yield the UI thread between enrichment batches: the whole
                        // loop used to run as one multi-hundred-ms block when the
                        // tab opened (an air-countdown resolution per row).
                        if (recommIndex % 10 == 0 && recommIndex < recomm.Count)
                            await Task.Yield();
                    }

                    Recommendations.ReplaceRange(recomm);
                    _loadedRecomm = true;
                    NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                }
                catch (Exception)
                {
                    NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                }
                finally
                {
                    LoadingRecommendations = false;
                }
            });
        }
    }
}

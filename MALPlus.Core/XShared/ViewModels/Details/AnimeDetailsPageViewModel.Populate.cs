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
        private void PopulateData(bool clearEnrichment = true)
        {
            if (clearEnrichment)
            {
                Reviews.Clear();
                Recommendations.ReplaceRange(Array.Empty<DirectRecommendationData>());
                RelatedAnime.Clear();
            }

            var model = _animeItemReference as AnimeItemViewModel;
            if (model != null && AnimeMode)
            {
                var day = -1;
                try
                {
                    day = StartDate != AnimeItemViewModel.InvalidStartEndDate &&
                          (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) ||
                           string.Equals(Status, "Not yet aired", StringComparison.CurrentCultureIgnoreCase))
                        ? (int) DateTime.Parse(StartDate).DayOfWeek + 1
                        : -1;
                }
                catch (Exception)
                {
                    day = -1;
                }

                DataCache.RegisterVolatileData(Id, new VolatileDataCache
                {
                    DayOfAiring = day,
                    GlobalScore = GlobalScore,
                    AirStartDate = StartDate == AnimeItemViewModel.InvalidStartEndDate ? null : StartDate
                });
                if (model != null)
                    model.Airing = day != -1;
                if (model.ParentAbstraction.TryRetrieveVolatileData())
                    model.UpdateVolatileDataBindings();

                var timeTillNextAir = TimeTillNextAir;
                if (!string.IsNullOrEmpty(timeTillNextAir))
                {
                    DataCache.UpdateVolatileDataWithTimeTillNextAir(MalId, timeTillNextAir);
                }
            }

            LeftDetailsRow = new List<Tuple<string, string>>();
            RightDetailsRow = new List<Tuple<string, string>>();
            var item = _animeItemReference as AnimeItemViewModel;
            if (AnimeMode || item == null)
            {
                LeftDetailsRow.Add(new Tuple<string, string>(AnimeMode ? "Episodes" : "Chapters",
                    AllEpisodes == 0 ? "?" : AllEpisodes.ToString()));
            }
            else
            {
                LeftDetailsRow.Add(new Tuple<string, string>(Settings.MangaFocusVolumes ? "Volumes" : "Chapters",
                    item.AllEpisodesFocused == 0 ? "?" : item.AllEpisodesFocused.ToString()));
            }

            LeftDetailsRow.Add(new Tuple<string, string>("Score", GlobalScore == 0 ? "N/A" : GlobalScore.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)));
            LeftDetailsRow.Add(new Tuple<string, string>("Start",
                StartDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(StartDate)
                    ? "?"
                    : StartDate.Contains("-00-00")
                        ? StartDate.Substring(0, 4)
                        : StartDate));
            RightDetailsRow.Add(new Tuple<string, string>("Type", Type));
            if (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) && ResourceLocator.AiringInfoProvider.TryGetCurrentEpisode(Id,out int ep))
            {
                RightDetailsRow.Add(new Tuple<string, string>("Status", $"{Status}\nCurrent ep. {ep}"));
            }
            else
                RightDetailsRow.Add(new Tuple<string, string>("Status", Status));
            RightDetailsRow.Add(new Tuple<string, string>("End",
                EndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(EndDate)
                    ? "?"
                    : EndDate.Contains("-00-00")
                        ? EndDate.Substring(0, 4)
                        : EndDate));

            RaisePropertyChanged(() => LeftDetailsRow);
            RaisePropertyChanged(() => RightDetailsRow);
            RaisePropertyChanged(() => StartYear);
            ViewModelLocator.GeneralMain.CurrentOffStatus = Title;

            DetailImage = _imgUrl;
            // Keep an already-resolved banner; otherwise seed with the poster
            // and (re)try the banner resolver only if not already resolved for this entry.
            if (string.IsNullOrEmpty(DetailBannerImage))
                DetailBannerImage = _imgUrl;
            if (_bannerResolvedForId != Id || _bannerResolvedForAnimeMode != AnimeMode)
                ResolveDetailBannerAsync();
            LoadingGlobal = false;

            _ = PreloadTabsInOrderAsync();

            //Launch UI updates without triggering inner update logic -> nothng to update
            UpdateAnimeReferenceUiBindings(Id);
        }

        private void PopulateStartEndDates()
        {
            try
            {
                var s = _animeItemReference?.StartDate;
                if (!string.IsNullOrEmpty(s) && s != AnimeItemViewModel.InvalidStartEndDate)
                {
                    if (s.EndsWith("-00-00") && int.TryParse(s.Substring(0, 4), out var yr))
                        _startDateTimeOffset = new DateTimeOffset(yr, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    else if (s.EndsWith("-00") && DateTime.TryParse(s.Substring(0, 7) + "-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ym))
                        _startDateTimeOffset = ym;
                    else
                        _startDateTimeOffset = DateTimeOffset.Parse(s);
                    StartDateValid = true;
                }
                else
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    StartDateValid = false;
                }
            }
            catch (Exception)
            {
                _startDateTimeOffset = DateTimeOffset.Now;
                StartDateValid = false;
            }
            try
            {
                var e = _animeItemReference?.EndDate;
                if (!string.IsNullOrEmpty(e) && e != AnimeItemViewModel.InvalidStartEndDate)
                {
                    if (e.EndsWith("-00-00") && int.TryParse(e.Substring(0, 4), out var yr))
                        _endDateTimeOffset = new DateTimeOffset(yr, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    else if (e.EndsWith("-00") && DateTime.TryParse(e.Substring(0, 7) + "-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ym))
                        _endDateTimeOffset = ym;
                    else
                        _endDateTimeOffset = DateTimeOffset.Parse(e);
                    EndDateValid = true;
                }
                else
                {
                    _endDateTimeOffset = DateTimeOffset.Now;
                    EndDateValid = false;
                }
            }
            catch (Exception)
            {
                _endDateTimeOffset = DateTimeOffset.Now;
                EndDateValid = false;
            }

            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            RaisePropertyChanged(() => MyStartDate);
            RaisePropertyChanged(() => MyEndDate);
            UpdateUserDatesInDetailsRows();
        }

        /// <summary>
///     Whether a status string means the entry will not change again. Covers both vocabularies:
///     anime says "Finished Airing", manga says "Finished Publishing", and older cache entries
///     still carry the raw snake_case or the pre-MapStatus "Finished".
/// </summary>
        private static bool IsFinishedStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return false;
            return status.StartsWith("Finished", StringComparison.CurrentCultureIgnoreCase) ||
                   status.Equals("Finished", StringComparison.CurrentCultureIgnoreCase);
        }

        private void ExtractData(AnimeGeneralDetailsData data, bool clearEnrichment = true)
        {
            var swx = System.Diagnostics.Stopwatch.StartNew();
            Title = _animeItemReference?.Title ?? data.Title;
            Type = NormalizeMediaType(data.Type);
            Status = data.Status;
            Synopsis = StripSynopsisCredit(data.Synopsis);
            StartDate = data.StartDate;
            EndDate = data.EndDate;
            GlobalScore = data.GlobalScore;
            GeneralRank = data.Rank > 0 ? $"#{data.Rank:N0}" : "";
            GeneralPopularity = data.Popularity > 0 ? $"#{data.Popularity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}" : "";
            GeneralStudios = data.Studios != null && data.Studios.Any() ? string.Join(", ", data.Studios) : "";
            GeneralFavorites = data.FavoritesCount > 0 ? data.FavoritesCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";
            GeneralMembers = data.MembersCount > 0 ? data.MembersCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";
            GeneralSeason = string.IsNullOrWhiteSpace(data.Season) ? "" : data.Season;
            TrailerUrl = data.TrailerUrl;
            _rankNumber = data.Rank;
            _popularityNumber = data.Popularity;
            _membersNumber = data.MembersCount;
            _favoritesNumber = data.FavoritesCount;
            ProducersText = data.Producers != null && data.Producers.Any()
                ? string.Join(", ", data.Producers)
                : "";
            // Tenrai's streaming list is AniDB's and is not resolved per region, so it is labelled
            // for what it is rather than sold as "where to watch".
            StreamingText = data.Streaming != null && data.Streaming.Any()
                ? string.Join(", ", data.Streaming)
                : string.Join(", ", data.Licensors ?? new List<string>());
            MoreInfoText = CleanMoreInfo(data.MoreInfo);
            _moreInfoExpandedFlag = false;
            // The text itself, not just the visibility: announcing only the flags is what left the
            // NOTE panel visible but blank.
            RaisePropertyChanged(() => MoreInfoText);
            RaisePropertyChanged(() => MoreInfoFullText);
            var fieldsMs = swx.ElapsedMilliseconds;
            _authorDetails = data.AuthorDetails != null && data.AuthorDetails.Count > 0
                ? data.AuthorDetails
                : (data.Authors ?? new List<string>())
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Select(n => new AuthorInfo { Id = 0, Name = n.Trim() })
                    .ToList();
            RaisePropertyChanged(() => HasMangaAuthors);
            RaisePropertyChanged(() => StaffTabTitle);
            FillGenreChips(data);
            FillLinkChips(data);
            FillAltTitles(data);
            // These four sections are shown through a computed flag, and the flag was being
            // announced further up, BEFORE the collections were filled. A bool property only
            // re-reads the view model when somebody says so, so every one of them stayed false
            // with content sitting in the collection behind it and the section never appeared.
            RaisePropertyChanged(() => GenresVisible);
            RaisePropertyChanged(() => StudiosVisible);
            RaisePropertyChanged(() => LinksVisible);
            RaisePropertyChanged(() => AltTitlesVisible);
            RaisePropertyChanged(() => MoreInfoVisible);
            RaisePropertyChanged(() => MoreInfoHasMore);
            RaisePropertyChanged(() => MoreInfoToggleVisible);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
            RaisePropertyChanged(() => ProducersVisible);
            _imgUrl = MalImageUrl.Normalize((_animeItemReference as AnimeItemViewModel)?.ImgUrl ?? data.ImgUrl);
            if (Settings.SelectedApiType == ApiType.Hummingbird)
                MalId = data.MalId;

            _broadcast = data.Broadcast ?? "";

            RaisePropertyChanged(() => Type);
            RaisePropertyChanged(() => ShowHeroEpisodesChip);
            RaisePropertyChanged(() => HeroEpisodesChipBind);
            RaisePropertyChanged(() => StartYear);
            RaisePropertyChanged(() => Status);
            RaisePropertyChanged(() => Title);
            RaisePropertyChanged(() => GeneralRank);
            RaisePropertyChanged(() => GeneralPopularity);
            RaisePropertyChanged(() => GeneralStudios);
            RaisePropertyChanged(() => GeneralFavorites);
            RaisePropertyChanged(() => GeneralMembers);
            RaisePropertyChanged(() => GeneralSeason);
            var chipsMs = swx.ElapsedMilliseconds - fieldsMs;

            _synonyms = data.Synonyms;
            _synonyms = _synonyms.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            for (var i = 0; i < _synonyms.Count; i++)
                _synonyms[i] = Regex.Replace(_synonyms[i], @" ?\(.*?\)", string.Empty);
            var synMs = swx.ElapsedMilliseconds - fieldsMs - chipsMs;
            //removes string from brackets (sthsth) lol ->  lol
            AllEpisodes = data.AllEpisodes;
            if (!AnimeMode)
            {
                AllVolumes = data.AllVolumes;
                var vm = _animeItemReference as AnimeItemViewModel;
                if (vm != null)
                {
                    vm.UpdateChapterData(data.AllEpisodes);
                }
            }



            var populateSw = System.Diagnostics.Stopwatch.StartNew();
            PopulateData(clearEnrichment);
            var populateMs = populateSw.ElapsedMilliseconds;
            var totalMs = swx.ElapsedMilliseconds;
            if (totalMs > 80)
                CoreLog.Warn("Perf", $"details-extract fields={fieldsMs}ms chips={chipsMs}ms synon={synMs}ms populate={populateMs}ms total={totalMs}ms id={Id}");
        }

        private async Task FetchData(bool force = false, PageIndex? sourcePage = null, bool clearEnrichment = true)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            LoadingGlobal = true;
            try
            {
                var data =
                    await
                        new AnimeGeneralDetailsQuery().GetAnimeDetails(force, Id.ToString(), Title, AnimeMode,
                            sourcePage != null
                                ? sourcePage == PageIndex.PageCharacterDetails ||
                                  sourcePage == PageIndex.PageStaffDetails
                                    ? (ApiType?) ApiType.Mal
                                    : null
                                : null);
                var queryMs = sw.ElapsedMilliseconds;
                ExtractData(data, clearEnrichment);
                var extractMs = sw.ElapsedMilliseconds - queryMs;
                if (queryMs > 80 || extractMs > 80)
                    CoreLog.Warn("Perf", $"details-fetch query={queryMs}ms extract={extractMs}ms id={Id}");
            }
            catch (Exception)
            {

                LoadingGlobal = false;
                // no internet?
            }

        }

        /// <summary>
        ///     Pull-to-refresh path: reloads what the user is looking at now
        ///     (details, already-loaded cast/staff) and refreshes the long-tail
        ///     sections in the background. Awaiting every section made a pull
        ///     on a huge series (One Piece: 1100+ episodes) spin for 30s+
        ///     while episodes/reviews/recommendations crawled in sequence.
        /// </summary>
        public async Task RefreshEssentialsAsync()
        {
            await FetchData(true);
            await LoadDetails(true);
            if (_loadedCharacters)
                try { await LoadCharacters(true); } catch { }

            _ = RefreshInBackgroundAsync(() => LoadEpisodes(true));
            _ = RefreshInBackgroundAsync(() => LoadRecommendations(true));
            _ = RefreshInBackgroundAsync(() => LoadRelatedAnime(true));
            _ = RefreshInBackgroundAsync(() => LoadReviews(true));
            _ = RefreshAiringAsync();
        }

        private static async Task RefreshInBackgroundAsync(Func<Task> load)
        {
            try { await load(); } catch { }
        }

        public async Task RefreshDataAsync()
        {
            await FetchData(true);
            await LoadDetails(true);
            try { await LoadEpisodes(true); } catch { }
            try { await LoadRecommendations(true); } catch { }
            try { await LoadRelatedAnime(true); } catch { }
            try { await LoadReviews(true); } catch { }
            if (_loadedCharacters)
                try { await LoadCharacters(true); } catch { }

            // Pulling to refresh has to reach the airing data too. It used to reload the
            // description, the cast and the reviews while the countdown and the last aired
            // timestamp kept answering from their stored value, so a refresh appeared to change
            // a page that then went back to quoting a stale episode.
            await RefreshAiringAsync();
        }

        /// <summary>
        ///     Re-reads the declared airing data for this entry, ignoring whatever is stored.
        /// </summary>
        private async Task RefreshAiringAsync()
        {
            if (!AnimeMode)
                return;
            if (!string.IsNullOrWhiteSpace(Status) &&
                !MALPlus.XShared.Utils.AirTimeUtils.IsCurrentlyAiringStatus(Status) &&
                Status.IndexOf("Not yet", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            try
            {
                if (MalId > 0)
                    await MALPlus.XShared.Comm.Anime.AniListScheduleClient.InvalidateAsync(MalId);

                // Resolve the countdown again, ignoring what is stored, and publish it: the hero subscribes
                // to the property rather than reading the broadcast slot on its own.
                var nextAir = await MALPlus.XShared.BL.AiringDatumRepository.GetNextAirUtcAsync(MalId, true);
                MALPlus.XShared.Utils.DataCache.UpdateVolatileDataWithNextAir(MalId, nextAir);
                RaisePropertyChanged(() => TimeTillNextAir);

                // The hero reads its schedule from AniList directly, so ask again rather than
                // waiting for the stored copy to expire on its own.
                await UpdateLastAiredFromScheduleAsync();
            }
            catch (Exception)
            {
                // Airing is an enhancement: a failure here must not fail the whole refresh.
            }
        }

        public async void RefreshData()
        {
            await RefreshDataAsync();
        }

        public event EmptyEventHander OnDetailsLoaded;
        public event Action<string> RequestVideoPlayback;

        public void PlayVideoInApp(string url)
        {
            if (!string.IsNullOrEmpty(url))
                RequestVideoPlayback?.Invoke(url);
        }

        public event Action<string> RequestWebNavigation;

        public void OpenWebPageInApp(string url)
        {
            if (!string.IsNullOrEmpty(url))
                RequestWebNavigation?.Invoke(url);
        }





        private static string NormalizeMediaType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return type;

            var parts = type.Replace('_', ' ').Trim().Split(' ');
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0 && char.IsLower(parts[i][0]))
                    parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }

        private static string StripSynopsisCredit(string synopsis)
        {
            if (string.IsNullOrEmpty(synopsis)) return synopsis;
            return Regex.Replace(synopsis, @"[\[\(]?\s*Written by MAL[ _]Rewrite\s*[\]\)]?",
                string.Empty, RegexOptions.IgnoreCase).TrimEnd();
        }

        private static DateTime? ComputeNextAirFromEpisodes(IEnumerable<AnimeEpisode> episodes, DateTime nowUtc)
            => AirTimeUtils.ComputeNextAirFromEpisodes(episodes, nowUtc);

        private static DateTime? ComputeNextAirDate(string broadcast, DateTime nowUtc)
            => AirTimeUtils.ComputeNextAirDate(broadcast, nowUtc);
    }
}

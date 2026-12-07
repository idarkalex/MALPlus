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
        public Task LoadDetails(bool force = false)
        {
            if (_loadedDetails && !force)
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadDetails), async () =>
            {
                LoadingDetails = true;
                try
                {
                    if (await LoadDetailsCoreAsync(force))
                        ++PivotVersion;
                }
                finally
                {
                    LoadingDetails = false;
                }
            });
        }

        private readonly Dictionary<string, Task> _inFlightTabLoads = new Dictionary<string, Task>();

        // Serializes InitAsync: the VM is a singleton shared by every details page instance,
        // so two rapid navigations used to interleave reset/fetch and leave the visible page
        // in the reset (empty) state of the losing init.
        private readonly SemaphoreSlim _initGate = new SemaphoreSlim(1, 1);

        /// <summary>
        ///     Runs a tab loader at most once at a time. The open-time preload and the
        ///     fragment's TabSelected can ask for the same tab; the second caller has to
        ///     AWAIT the running load, not return early, otherwise it reads
        ///     <c>XxxLoaded == false</c> and never refreshes its bindings.
        /// </summary>
        private async Task RunTabLoadOnce(string key, Func<Task> body)
        {
            // Key by task name, current entry ID and mode so tasks from different anime never collide or hijack each other
            var fullKey = $"{key}_{MalId}_{AnimeMode}";
            Task running;
            lock (_inFlightTabLoads)
            {
                if (_inFlightTabLoads.TryGetValue(fullKey, out var existing) && !existing.IsCompleted)
                {
                    running = existing;
                }
                else
                {
                    running = body();
                    _inFlightTabLoads[fullKey] = running;
                }
            }

            try
            {
                await running;
            }
            finally
            {
                lock (_inFlightTabLoads)
                {
                    if (_inFlightTabLoads.TryGetValue(fullKey, out var current) && ReferenceEquals(current, running))
                        _inFlightTabLoads.Remove(fullKey);
                }
            }
        }

        /// <summary>
        ///     Waits for MalId to be resolved before a network tab runs. Init leaves it at -1
        ///     ("we will find this thing later") and the real id only lands with the details
        ///     payload, so a tab asked for too early would query with a bogus id.
        /// </summary>
        private async Task<bool> WaitForMalIdAsync(int entryId)
        {
            for (var i = 0; i < 40; i++)
            {
                if (Id != entryId) return false;
                if (MalId > 0) return true;
                await Task.Delay(100);
            }
            return MalId > 0;
        }

        private static long _lastUserScrollTicks;

        /// <summary>
        ///     Called from the page's scroll handler. The tab warm-up reads it to stay out of the
        ///     way while the reader is actually dragging the list: that is precisely when the ANR
        ///     reported the main thread missing MotionEvent MOVE, and a warm-up step landing on
        ///     the same moment adds a parse and a batch of property notifications to a thread that
        ///     already has work queued.
        /// </summary>
        public void NotifyUserScrolled()
        {
            _lastUserScrollTicks = Environment.TickCount64;
        }

        private static async Task WaitForScrollIdleAsync()
        {
            // 700ms without a scroll event counts as idle.
            while (Environment.TickCount64 - _lastUserScrollTicks < 700)
                await Task.Delay(150);
        }

        /// <summary>
        ///     Puts just the newest page of episodes on screen. The full walk of a long-runner is
        ///     twelve requests and tens of megabytes of JSON, and the Episodes tab asks for the
        ///     full list itself the moment it is opened. Doing it during the open is what made
        ///     every visit to a long-running title allocate ~30MB before the reader had touched
        ///     anything, and that churn is what ended in the gen2 collection that froze the UI.
        ///     The hero's countdown and the first rows come from this page, so the tab is never
        ///     empty while the rest is still on the network.
        /// </summary>
        private async Task PreloadEpisodesHeadAsync()
        {
            if (!AnimeMode)
                return;
            var currentAnimeId = MalId;
            if (currentAnimeId <= 0)
                return;
            var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
            if (!isAiring)
                return;
            try
            {
                var head = await new AnimeEpisodesQuery().GetLastEpisodesWithScheduleAsync(currentAnimeId);
                if (head == null || head.Count == 0 || MalId != currentAnimeId)
                    return;
                foreach (var ep in head)
                    ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                PublishEpisodes(head);
            }
            catch
            {
                // the tab fetches the list on tap regardless
            }
        }

        /// <summary>
        ///     Warms the tabs in the order the user actually reaches them, but only once the
        ///     entry has settled: Details and the newest episode page are immediate, the heavy
        ///     poster/review tabs wait a few seconds so a visitor who is just passing through
        ///     never pays for them. The page loads any tab on tap in the meantime.
        /// </summary>
        private async Task PreloadTabsInOrderAsync()
        {
            var entryId = Id;
            var entryAnimeMode = AnimeMode;

            //MalId is deliberately NOT part of this guard. Init sets it to -1 and the real value
            //only arrives with the details payload, so comparing it here aborted the whole chain
            //right after the first tab: the tabs then only ever loaded when tapped, because the
            //page's TabSelected path has no such guard.
            bool StillCurrent() => Id == entryId && AnimeMode == entryAnimeMode;

            //Details belongs to the immediate open (first tab the user expects to be there on
            //arrival) but its scrape is the slowest call on the page. It is started FIRST and
            //NOT awaited before the chain moves on: serialising every other tab behind it is
            //what left them all cold until they were tapped.
            var detailsLoad = LoadDetails();

            // Let the entry settle before warming anything else. Bouncing between titles (which
            // is exactly when the app used to freeze) started the whole chain for every entry
            // the user passed through. Details still starts immediately above; the rest is
            // skipped if the reader has already moved on.
            await Task.Delay(1500);
            if (!StillCurrent())
            {
                try { await detailsLoad; } catch { }
                return;
            }

            // Only the newest episode page: see PreloadEpisodesHeadAsync.
            if (AnimeMode && await WaitForMalIdAsync(entryId))
            {
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                {
                    try { await detailsLoad; } catch { }
                    return;
                }
                try { await PreloadEpisodesHeadAsync(); }
                catch { }
            }

            // The remaining tabs are a reader's convenience, not a browsing cost. A visitor who
            // is still here after a few seconds gets them warm; one who is already scrolling or
            // has moved on never pays for them. The page loads any of them on tap in the
            // meantime, which is the path that used to be broken and is now guarded by
            // RunTabLoadOnce.
            await Task.Delay(4000);
            if (!StillCurrent())
            {
                try { await detailsLoad; } catch { }
                return;
            }

            var steps = new Func<Task>[]
                         {
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadReviews(); },
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadRecommendations(); },
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadRelatedAnime(); },
                             async () => { if (await WaitForMalIdAsync(entryId)) await LoadCharacters(); }
                         };

            //The remembered tab goes FIRST, and the rest keep the canonical order. Rotating the
            //whole chain used to push Episodes and Reviews behind the slow poster grids, which is
            //precisely the "the tabs only load when I tap them" behaviour. Tab 0 is General
            //(already on screen), tab 1 is Episodes and tab 2 is Details (both handled above),
            //so tab N maps to step N-3.
            var preferred = -1;
            try { preferred = Settings.DetailsLastTab - 3; }
            catch { }
            if (preferred < 0 || preferred >= steps.Length)
                preferred = -1;

            if (preferred >= 0)
            {
                await Task.Delay(1);
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                {
                    try { await detailsLoad; } catch { }
                    return;
                }
                try
                {
                    await steps[preferred]();
                }
                catch (Exception)
                {
                }
            }

            for (var i = 0; i < steps.Length; i++)
            {
                if (i == preferred)
                    continue;
                var step = steps[i];

                // hand the UI thread and CPU back between tabs so the entry stays interactive
                await Task.Delay(400);
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                    break;
                try
                {
                    await step();
                }
                catch (Exception)
                {
                    // a tab that fails to warm up is still loadable on tap
                }

                if (!StillCurrent())
                    break;
            }

            try { await detailsLoad; }
            catch { }
        }

        private async Task<bool> LoadDetailsCoreAsync(bool force)
        {
            var leftGenres = new List<string>();
            var rightGenres = new List<string>();
            var information = new List<Tuple<string, string>>();
            var stats = new List<Tuple<string, string>>();
            var openings = new List<string>();
            var endings = new List<string>();
            var studiosBackfill = "";
            var seasonBackfill = "";
            var rankBackfill = "";
            var popularityBackfill = "";
            var membersBackfill = "";
            var favoritesBackfill = "";
            var hasBroadcast = false;
            ExactAiringTimeData airingTime = null;
            var requestId = Id;
            var requestMalId = MalId;
            var requestAnimeMode = AnimeMode;
// Manga statuses come through as "Finished Publishing" (was a bare "Finished" before MapStatus
// learned the manga vocabulary), so an equality test against "Finished" never matched and every
// finished manga was treated as still airing: 1-day TTL re-fetches and no permanent cache entry.
var isAiring = !IsFinishedStatus(Status);
            var data = await new AnimeDetailsMalQuery(requestMalId, requestAnimeMode).GetDetails(force, isAiring);
            if (data == null || requestId != Id || requestMalId != MalId || requestAnimeMode != AnimeMode)
                return false;

            try
            {
                var i = 1;
                foreach (var genre in data.Information.FirstOrDefault(s => s.StartsWith("Genres:"))?.Substring(7).Split(',') ?? Enumerable.Empty<string>())
                {
                    if (i % 2 == 0)
                        leftGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    else
                        rightGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    i++;
                }
            }
            catch
            {

            }

            try
            {
                if (Id == 5680 || Id == 7791 || Id == 9617)
                {
                    var musicIndex = leftGenres.FindIndex(genre => genre.Trim() == "Music");
                    if (musicIndex >= 0)
                        leftGenres[musicIndex] = "Certainly NOT Music Anime...";
                    else
                    {
                        musicIndex = rightGenres.FindIndex(genre => genre.Trim() == "Music");
                        if (musicIndex >= 0)
                            rightGenres[musicIndex] = "Certainly NOT Music Anime...";
                    }
                }
            }
            catch
            {

            }

            foreach (var info in data.Information)
            {
                try
                {
                    var infoString = info;
                    if (info.StartsWith("Genres:"))
                        continue;
                    infoString = infoString.Replace(", add some", "");
                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Broadcast" && value != "Unknown")
                    {
                        hasBroadcast = true;
                        airingTime = data.ExtractAiringTime();
                    }

// Only what the hero genuinely already prints is dropped. Aired and Premiered used to be
                    // filtered out here too, on the grounds that the hero has the year; but the hero
                    // says neither the season nor when the run ended, so the merged tab needs both
                    // and they were arriving as nothing.
                    var duplicated = label == "Type" || label == "Episodes" || label == "Status" || label == "Studios";
                    if (label == "Studios" && string.IsNullOrEmpty(GeneralStudios))
                        studiosBackfill = value;
                    if (label == "Premiered" && string.IsNullOrEmpty(GeneralSeason))
                        seasonBackfill = value;
                    if (!duplicated)
                        information.Add(new Tuple<string, string>(label, value));
                }
                catch (Exception)
                {

                }

            }
            if(_synonyms?.Any() ?? false)
                information.Add(new Tuple<string, string>("Alt. Titles", string.Join("\n", _synonyms)));

            foreach (var statistic in data.Statistics)
            {
                try
                {
                    var scoredByMatch = Regex.Match(statistic, @"\(scored by\s+([^)]+)\)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var infoString = statistic;
                    var pos = infoString.IndexOf("1 indicates", StringComparison.Ordinal);
                    if (pos != -1)
                        continue;
                    pos = infoString.IndexOf("2 based", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();
                    pos = infoString.IndexOf("(scored", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();

                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Rank" && string.IsNullOrEmpty(GeneralRank))
                        rankBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Popularity" && string.IsNullOrEmpty(GeneralPopularity))
                        popularityBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Members" && string.IsNullOrEmpty(GeneralMembers))
                        membersBackfill = value;
                    if (label == "Favorites" && string.IsNullOrEmpty(GeneralFavorites))
                        favoritesBackfill = value;
                    if (label == "Score")
                    {
                        if (scoredByMatch.Success && !string.IsNullOrWhiteSpace(scoredByMatch.Groups[1].Value))
                            stats.Add(new Tuple<string, string>("Scored by", scoredByMatch.Groups[1].Value.Trim()));
                        continue;
                    }
                    if (label == "Rank" || label == "Popularity" || label == "Members" || label == "Favorites")
                        continue;
                    if (!string.IsNullOrWhiteSpace(value))
                        stats.Add(new Tuple<string, string>(label, value));
                }
                catch
                {

                }

            }

            openings.AddRange(data.Openings.Where(op => !string.IsNullOrWhiteSpace(op)));
            endings.AddRange(data.Endings.Where(ed => !string.IsNullOrWhiteSpace(ed)));

            if (hasBroadcast && _animeItemReference is AnimeItemViewModel vm)
            {
                if (airingTime != null)
                {
                    if (!DataCache.TryRetrieveDataForId(Id, out _))
                        DataCache.RegisterVolatileData(Id, new VolatileDataCache());
                    DataCache.UpdateVolatileDataWithExactDate(Id, airingTime);
                    vm.ParentAbstraction.ExactAiringTime = airingTime;
                }
                else
                    DataCache.RegisterVolatileDataAiringTimeFetchFailure(Id);
            }

            LeftGenres.Clear();
            foreach (var genre in leftGenres)
                LeftGenres.Add(genre);
            RightGenres.Clear();
            foreach (var genre in rightGenres)
                RightGenres.Add(genre);
            Information.Clear();
            foreach (var item in information)
                Information.Add(item);
            Stats.Clear();
            foreach (var item in stats)
                Stats.Add(item);
            OPs.Clear();
            foreach (var opening in openings)
                OPs.Add(opening);
            EDs.Clear();
            foreach (var ending in endings)
                EDs.Add(ending);
            RaisePropertyChanged(() => OpEdVisible);
            RaisePropertyChanged(() => OpsVisible);
            RaisePropertyChanged(() => EdsVisible);
RaisePropertyChanged(() => OpEdEmptyVisible);
                // These three are answered off GeneralStudios and the two new production strings, and
                // all three can still be filled by the scrape backfills that run AFTER the block which
                // first announced them. Asking again here is what stops PRODUCTION from rendering as
                // an empty box under a heading.
RaisePropertyChanged(() => ProducersVisible);
              // The trailer button binds IsVisible to HasTrailer, so that is the name the view has
              // to hear. Announcing TrailerUrl does nothing for it: a computed bool only re-reads
              // when its own name comes through, which is the same trap already fixed for the
              // section flags just above. Without this the button only ever appears on the second
              // entry opened in a session, because by then the singleton already held a trailer
              // from the first one and the binding evaluated true when the page attached.
              RaisePropertyChanged(() => HasTrailer);
                    RaisePropertyChanged(() => MalStatsVisible);
                OpEdThemes = new List<AnimeThemesHelper.ThemeVideo>();

            if (string.IsNullOrEmpty(GeneralStudios) && !string.IsNullOrEmpty(studiosBackfill))
                GeneralStudios = studiosBackfill;
            if (string.IsNullOrEmpty(GeneralSeason) && !string.IsNullOrEmpty(seasonBackfill))
                GeneralSeason = seasonBackfill;
            if (string.IsNullOrEmpty(GeneralRank) && !string.IsNullOrEmpty(rankBackfill))
                GeneralRank = rankBackfill;
            if (string.IsNullOrEmpty(GeneralPopularity) && !string.IsNullOrEmpty(popularityBackfill))
                GeneralPopularity = popularityBackfill;
            if (string.IsNullOrEmpty(GeneralMembers) && !string.IsNullOrEmpty(membersBackfill))
                GeneralMembers = membersBackfill;
            if (string.IsNullOrEmpty(GeneralFavorites) && !string.IsNullOrEmpty(favoritesBackfill))
                GeneralFavorites = favoritesBackfill;

            // The scrape can only offer these as text, so the numeric fields the compact rows need
            // are recovered from the backfill when the structured payload had nothing.
            if (_rankNumber <= 0) _rankNumber = ParseLeadingNumber(rankBackfill);
            if (_popularityNumber <= 0) _popularityNumber = ParseLeadingNumber(popularityBackfill);
            if (_membersNumber <= 0) _membersNumber = ParseLeadingNumber(membersBackfill);
            if (_favoritesNumber <= 0) _favoritesNumber = ParseLeadingNumber(favoritesBackfill);

            BuildDetailsRows(information, stats, GeneralSeason);

            _loadedDetails = true;
            DetailedDataVisibility = true;
            DetailsAvailable = true;
            RaisePropertyChanged(() => GeneralStudios);
            RaisePropertyChanged(() => GeneralSeason);
            RaisePropertyChanged(() => GeneralRank);
            RaisePropertyChanged(() => GeneralPopularity);
            RaisePropertyChanged(() => GeneralMembers);
            RaisePropertyChanged(() => GeneralFavorites);
            RaisePropertyChanged(() => AnimeMode);
            OnDetailsLoaded?.Invoke();

            if ((openings.Count > 0 || endings.Count > 0) && !string.IsNullOrEmpty(Title))
            {
                var atId = Id;
                var atAnime = AnimeMode;
                _ = Task.Run(async () =>
                {
                    // By MAL id, not by name. A name is what the two sources disagree about: AnimeThemes
                    // calls Psyren "PSYЯEN", with a Cyrillic letter, so a search by the name this app
                    // uses finds nothing at all and the tab had no video for it. The id is the same
                    // number on both sides.
                    var themes = await AnimeThemesHelper.GetThemesAsync(atId);
                    System.Diagnostics.Debug.WriteLine(
                        $"MALPlus Themes preload id={atId} themes={themes?.Count ?? 0}");
                    // Keep the result: tapping an OP/ED needs it to match against, and the
                    // in-memory AnimeThemes cache dies with the process.
                    OpEdThemes = themes;
                });
            }
            return true;
        }

        /// <summary>
        ///     Puts a partial episode list on screen while the full one is still being fetched.
        ///     The tab stops showing a bare loading panel as soon as there is anything to read.
        /// </summary>
        private void PublishEpisodes(List<AnimeEpisode> source)
        {
            if (source == null || source.Count == 0)
                return;

            // Newest first, exactly like the full list this is replaced by: the point of showing a
            // partial list early is that the episode just aired is already the top row.
            var ordered = source
                .OrderByDescending(ep => ep.AiredDate ?? DateTime.MinValue)
                .ThenByDescending(ep => ep.EpisodeId)
                .ToList();

            foreach (var ep in ordered)
            {
                ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
            }

            Episodes.ReplaceRange(ordered);

            RaisePropertyChanged(() => Episodes);
            RaisePropertyChanged(() => EpisodesLoaded);
            // The hero's LAST AIRED used to be refreshed only after the FULL episode list
            // landed, so for a twelve page series it waited for all twelve requests before
            // showing anything. This callback is the newest page, which is exactly what the
            // hero needs, so the countdown now appears with the first batch.
            UpdateLastAired();
            if (AnimeMode && !string.IsNullOrWhiteSpace(Status) &&
                Status.IndexOf("Airing", StringComparison.OrdinalIgnoreCase) >= 0)
                _ = UpdateLastAiredFromScheduleAsync();
        }

        private int _estimatedTotalEpisodes;
        public int EstimatedTotalEpisodes
        {
            get => _estimatedTotalEpisodes;
            private set
            {
                if (_estimatedTotalEpisodes == value) return;
                _estimatedTotalEpisodes = value;
                RaisePropertyChanged(() => EstimatedTotalEpisodes);
            }
        }

        public Task LoadEpisodes(bool force = false)
        {
            if (!AnimeMode) return Task.CompletedTask;
            if (_loadedEpisodes && !force && Episodes.Count > 0) return Task.CompletedTask;
            var currentAnimeId = MalId;
            return RunTabLoadOnce(nameof(LoadEpisodes), async () =>
            {
                EstimatedTotalEpisodes = 0;
                LoadingEpisodes = true;
                try
                {
                    var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
                    var cached = force ? null : await DataCache.RetrieveAnimeEpisodes(currentAnimeId, isAiring);
                    List<AnimeEpisode> episodes = null;

                    if (cached != null && cached.Count > 0)
                    {
                        EstimatedTotalEpisodes = (int)cached.Max(e => e.EpisodeId);
                        foreach (var ep in cached)
                            ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                        PublishEpisodes(cached);
                        LoadingEpisodes = false;
                    }

                    // The forum thread index is an enrichment for airing series where newest episodes
                    // might lack topic links. It runs in the background and does NOT block the UI.
                    Task<Dictionary<int, string>> forumTask = isAiring ? Task.Run(async () =>
                    {
                        try
                        {
                            return await new AnimeEpisodeForumQuery(currentAnimeId, true).GetEpisodeTopicsAsync();
                        }
                        catch
                        {
                            return null;
                        }
                    }) : null;

                    if (!isAiring && cached != null && cached.Count > 0)
                    {
                        episodes = cached;
                    }
                    else
                    {
                        var query = new AnimeEpisodesQuery();
                        episodes = await query.GetEpisodesPrioritizedAsync(
                            currentAnimeId,
                            MyEpisodes,
                            isAiring,
                            force,
                            onFirstPageReady: (firstPage, estimatedTotal) =>
                            {
                                if (MalId != currentAnimeId || firstPage == null || firstPage.Count == 0)
                                    return;
                                EstimatedTotalEpisodes = estimatedTotal;
                                foreach (var ep in firstPage)
                                    ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                                PublishEpisodes(firstPage);
                                LoadingEpisodes = false;
                            });

                        if ((episodes == null || episodes.Count == 0) && isAiring)
                            episodes = await query.GetEpisodesWithScheduleAsync(currentAnimeId, force);
                        if ((episodes == null || episodes.Count == 0) && cached != null && cached.Count > 0)
                            episodes = cached;
                    }
                    var fromStale = false;

                    // serve the expired cache when the network failed, rather than a blank tab
                    // (never re-save it: resaving would reset the timestamp and break the daily refetch)
                    if (episodes == null || episodes.Count == 0)
                    {
                        var stale = await DataCache.RetrieveAnimeEpisodesStale(currentAnimeId);
                        if (stale != null && stale.Count > 0)
                        {
                            episodes = stale;
                            fromStale = true;
                        }
                    }

                    // Guard: discard if the user navigated to another anime while this fetch was in progress
                    if (MalId != currentAnimeId)
                        return;

                    if (episodes == null || episodes.Count == 0)
                    {
                        if (Episodes.Count > 0)
                        {
                            UpdateLastAired();
                            RaisePropertyChanged(() => TimeTillNextAir);
                        }
                        return;
                    }

                    if (!fromStale && !ReferenceEquals(episodes, cached))
                        await DataCache.SaveAnimeEpisodes(currentAnimeId, episodes);

                    // Guard: verify we are still on the same anime before updating the observable collection
                    if (MalId != currentAnimeId)
                        return;

                    // Only chapters that are known to have aired are listed.
                    var display = episodes;

                    // A running series is read from the newest downwards, which is the whole point of
                    // watching one: the episode that just went up has to be the first row. The query
                    // hands every list over oldest first, so the reversal belongs here, and only for a
                    // series still airing. Finished ones stay in reading order.
                    if (isAiring)
                    {
                        display = display
                            .OrderByDescending(ep => ep.AiredDate ?? DateTime.MinValue)
                            .ThenByDescending(ep => ep.EpisodeId)
                            .ToList();
                    }

                    foreach (var ep in display)
                        ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                    Episodes.ReplaceRange(display);
                    _loadedEpisodes = true;
                    UpdateLastAired();
                    if (isAiring)
                        await UpdateLastAiredFromScheduleAsync();
                    RaisePropertyChanged(() => TimeTillNextAir);

                    // Immediately dismiss the loading state so episodes show without delay
                    LoadingEpisodes = false;

                    // Forum thread links are patched in background without blocking the UI
                    if (forumTask != null)
                    {
                        var loadedFor = currentAnimeId;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var topics = await forumTask;
                                if (topics != null && topics.Count > 0 && MalId == loadedFor)
                                {
                                    foreach (var ep in Episodes)
                                    {
                                        if (ep.EpisodeId > 0 && topics.TryGetValue((int)ep.EpisodeId, out var topic))
                                            ep.ForumUrl = topic;
                                    }
                                }
                            }
                            catch { }
                        });
                    }

                    if (_animeItemReference is AnimeItemViewModel itemVm && MalId == currentAnimeId)
                    {
                        DateTime? nextAirUnified = null;
                        MALPlus.XShared.BL.AiringInfoProvider.AiringData sched = null;
                        if (ResourceLocator.AiringInfoProvider != null &&
                            ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(currentAnimeId, out var declared) &&
                            (declared > DateTime.UtcNow || AirTimeUtils.IsInAiringWindow(declared, DateTime.UtcNow)))
                        {
                            nextAirUnified = declared;
                        }
                        else if (ResourceLocator.AiringInfoProvider != null &&
                                 ResourceLocator.AiringInfoProvider.TryGetEntry(currentAnimeId, out sched) && sched.Episodes != null && sched.Episodes.Count > 0)
                        {
                            var schedEps = sched.Episodes.Select(e => DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).UtcDateTime).Where(d => d <= DateTime.UtcNow).OrderBy(d => d).ToList();
                            if (schedEps.Count > 0)
                            {
                                var pseudo = schedEps.Select(d => new MALPlus.Models.Models.Anime.AnimeEpisode { AiredDate = d }).ToList();
                                nextAirUnified = AirTimeUtils.ComputeNextAirFromEpisodes(pseudo, DateTime.UtcNow);
                            }
                        }
                        if (!nextAirUnified.HasValue && Episodes.Count > 0)
                            nextAirUnified = AirTimeUtils.ComputeNextAirFromEpisodes(Episodes, DateTime.UtcNow);
                        if (nextAirUnified.HasValue)
                            itemVm.SetNextAirCache(nextAirUnified);
                        else if (Episodes.Count == 0 && (sched == null || sched.Episodes == null || sched.Episodes.Count == 0))
                        {
                            DataCache.UpdateVolatileDataWithNextAir(currentAnimeId, null);
                            itemVm.TimeTillNextAirCache = "";
                        }
                        else
                            itemVm.RefreshTimeTillNextAirInBackground();
                    }
                }
                catch (Exception)
                {
                }
                finally
                {
                    if (MalId == currentAnimeId)
                        LoadingEpisodes = false;
                }
            });
        }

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

                    foreach (var item in recomm)
                    {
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

        public Task LoadRelatedAnime(bool force = false)
        {
            if (_loadedRelated && !force && RelatedAnime.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadRelatedAnime), async () =>
            {
                LoadingRelated = true;
                try
                {
                    RelatedAnime.Clear();
                    var related = new List<RelatedAnimeData>();
                    await Task.Run(async () => related = await new AnimeRelatedQuery(MalId, AnimeMode).GetRelatedAnime(force));
                    if (related == null)
                    {
                        NoRelatedDataNoticeVisibility = true;
                        return;
                    }

                    // A long-runner returns a huge related list and every entry is an image cell.
                    // Binding all of them the moment the tab becomes visible blocked the main
                    // thread for over five seconds and the system killed the app with an ANR
                    // ("Input dispatching timed out", 269 slow frame callbacks). The grid
                    // virtualises, but the first batch still has to be measured and decoded, so
                    // the list itself has to be bounded.
                    if (related.Count > MaxRelatedEntries)
                        related = related.Take(MaxRelatedEntries).ToList();

                    // Pre-index library items once for O(1) matching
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

                    _loadedRelated = true;
                    foreach (var item in related)
                    {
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
                            if (string.IsNullOrEmpty(item.MediaType) && !string.IsNullOrEmpty(libraryViewModel.TypeTag))
                                item.MediaType = libraryViewModel.TypeTag;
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
                    }

                    RelatedAnime.ReplaceRange(related);
                    NoRelatedDataNoticeVisibility = RelatedAnime.Count <= 0;
                }
                catch (Exception)
                {
                }
                finally
                {
                    LoadingRelated = false;
                }
            });
        }


        public async Task LoadMangaAuthorsAsync(bool force = false)
        {
            if (AnimeMode || (_mangaAuthorsLoaded && !force))
                return;

            var entryId = Id;
            var authors = _authorDetails.Where(a => a.Id > 0).ToList();
            if (authors.Count == 0)
            {
                try
                {
                    var fresh = await new AnimeGeneralDetailsQuery().GetAnimeDetails(true, entryId.ToString(), Title, false);
                    if (Id != entryId)
                        return;
                    if (fresh?.AuthorDetails != null && fresh.AuthorDetails.Count > 0)
                    {
                        _authorDetails = fresh.AuthorDetails;
                        RaisePropertyChanged(() => StaffTabTitle);
                        RaisePropertyChanged(() => HasMangaAuthors);
                        authors = _authorDetails.Where(a => a.Id > 0).ToList();
                    }
                }
                catch { }
            }
            if (authors.Count == 0)
            {
                _mangaAuthorsLoaded = true;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
                return;
            }

            LoadingMangaAuthors = true;
            try
            {
                var results = new List<MangaAuthorProfile>();
                foreach (var author in authors)
                {
                    MALPlus.Models.Models.ScrappedDetails.StaffDetailsData staffData = null;
                    try
                    {
                        staffData = await new MALPlus.XShared.Comm.Details.StaffDetailsQuery(author.Id)
                            .GetStaffDetails(force);
                    }
                    catch { }

                    if (Id != entryId)
                        return;

                    var bio = staffData?.Details != null && staffData.Details.Count > 0
                        ? string.Join("\n\n", staffData.Details.Where(d => !string.IsNullOrWhiteSpace(d)))
                        : "";
                    if (!string.IsNullOrWhiteSpace(bio))
                        bio = Regex.Replace(bio, @"\s+\n", "\n").Trim();

                    var works = (staffData?.StaffPositions ?? new List<AnimeLightEntry>())
                        .Where(w => w != null && w.Id > 0)
                        .GroupBy(w => (w.Id, w.IsAnime))
                        .Select(g => g.First())
                        .Take(12)
                        .ToList();

                    results.Add(new MangaAuthorProfile
                    {
                        Id = author.Id,
                        Name = !string.IsNullOrWhiteSpace(staffData?.Name) ? staffData.Name : author.Name,
                        Role = author.Role,
                        ImgUrl = staffData?.ImgUrl ?? "",
                        Bio = bio,
                        Works = works
                    });
                }

                if (Id != entryId)
                    return;

                MangaAuthors.Clear();
                foreach (var item in results)
                    MangaAuthors.Add(item);
                _mangaAuthorsLoaded = true;
            }
            finally
            {
                LoadingMangaAuthors = false;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
            }
        }

        public async Task LoadCharacters(bool force = false)
        {
            bool alreadyLoaded = AnimeMode
                ? (_loadedCharacters && !force && MalId > 0 && AnimeStaffData != null)
                : (_loadedCharacters && !force && MalId > 0 && MangaCharacterData != null);
            if (alreadyLoaded)
                return;

            try
            {
                LoadingCharactersVisibility = true;
                LoadCharactersButtonVisibility = false;

                if (AnimeMode)
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetCharStaffData(force);
                    if (data == null)
                    {
                        return;
                    }
                    AnimeStaffData = new AnimeStaffDataViewModels(data);
                    MangaCharacterData = null;
                    _loadedCharacters = true;
                    var pairCount = AnimeStaffData?.AnimeCharacterPairs?.Count ?? 0;
                    var staffCount = AnimeStaffData?.AnimeStaff?.Count ?? 0;
                    CharactersGridVisibility = true;
                }
                else
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetMangaCharStaffData(force);
                    if (data == null)
                    {
                        return;
                    }
                    MangaCharacterData = data.AnimeCharacterPairs
                        .Select(p => new FavouriteViewModel(p.AnimeCharacter))
                        .ToList();
                    AnimeStaffData = null;
                    _loadedCharacters = true;
                    MangaCharacterGridVisibility = true;
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                LoadingCharactersVisibility = false;
                LoadCharactersButtonVisibility = false;
            }
        }


        public async Task<List<AnimeVideoData>> GetPromotionalVideosAsync(bool force = false)
        {
            if (AvailableVideos.Count > 0 && !force)
                return AvailableVideos.ToList();

            LoadingVideosVisibility = true;
            try
            {
                var videos = await new AnimeVideosQuery(Id).GetVideos(force);
                AvailableVideos.Clear();
                if (videos != null && videos.Count > 0)
                {
                    foreach (var animeVideoData in videos)
                    {
                        AvailableVideos.Add(animeVideoData);
                    }

                    _loadedVideos = true;
                    NoVideosNoticeVisibility = false;
                    return videos;
                }

                _loadedVideos = true;
                NoVideosNoticeVisibility = true;
                return new List<AnimeVideoData>();
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeDetails", $"Failed to load promotional videos: {ex.Message}");
                return new List<AnimeVideoData>();
            }
            finally
            {
                LoadingVideosVisibility = false;
            }
        }

        private async void LoadVideos(bool force = false)
        {
            if (LoadingVideosVisibility || (_loadedVideos && !force))
                return;
            await GetPromotionalVideosAsync(force);
        }

        public async Task OpenVideo(AnimeVideoData data)
        {
            try
            {
                var handler = RequestVideoPlayback;
                if (handler != null)
                    handler(data.YtLink);
                else
                    ResourceLocator.SystemControlsLauncherService.LaunchUri(new Uri(data.YtLink));
            }
            catch (Exception)
            {
                ResourceLocator.MessageDialogProvider.ShowMessageDialog("Something went wrong with loading this video, probably google has messed again with their api again... yay!","Unable to load youtube video!");
            }
        }
    }
}

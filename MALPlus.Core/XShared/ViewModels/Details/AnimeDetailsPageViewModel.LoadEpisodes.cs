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
        private void ApplyEpisodesWatchedState(IEnumerable<AnimeEpisode> episodes)
        {
            if (episodes == null)
                return;

            var animeId = MalId > 0 ? MalId : Id;
            var watched = MyEpisodes;
            foreach (var ep in episodes)
            {
                if (ep == null)
                    continue;
                var inProgress = ep.EpisodeId > 0 && ep.EpisodeId <= watched;
                var skipped = inProgress && DataCache.IsEpisodeSkipped(animeId, ep.EpisodeId);
                ep.IsWatched = inProgress && !skipped;
                ep.IsSkipped = skipped;
            }
        }

        private void RefreshEpisodesWatchedState()
        {
            if (Episodes == null || Episodes.Count == 0)
                return;

            ApplyEpisodesWatchedState(Episodes);
        }

        public void ToggleEpisodeWatched(AnimeEpisode episode)
        {
            if (episode == null || episode.EpisodeId <= 0 || episode.EpisodeId > MyEpisodes)
                return;

            var animeId = MalId > 0 ? MalId : Id;
            var skipped = DataCache.ToggleEpisodeSkipped(animeId, episode.EpisodeId);
            episode.IsSkipped = skipped;
            episode.IsWatched = !skipped;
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

            ApplyEpisodesWatchedState(ordered);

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
                    await DataCache.EnsureSkippedEpisodesLoadedAsync();
                    var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
                    var cached = force ? null : await DataCache.RetrieveAnimeEpisodes(currentAnimeId, isAiring);
                    List<AnimeEpisode> episodes = null;

                    if (cached != null && cached.Count > 0)
                    {
                        EstimatedTotalEpisodes = (int)cached.Max(e => e.EpisodeId);
                        ApplyEpisodesWatchedState(cached);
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
                                ApplyEpisodesWatchedState(firstPage);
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

                    ApplyEpisodesWatchedState(display);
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
    }
}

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
            if (!AnimeMode || _loadedEpisodes || Episodes.Count > 0)
                return;
            var currentAnimeId = MalId;
            if (currentAnimeId <= 0)
                return;
            var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
            if (!isAiring)
                return;
            try
            {
                await DataCache.EnsureSkippedEpisodesLoadedAsync();
                var head = await new AnimeEpisodesQuery().GetLastEpisodesWithScheduleAsync(currentAnimeId);
                if (head == null || head.Count == 0 || MalId != currentAnimeId || _loadedEpisodes || Episodes.Count > 0)
                    return;
                ApplyEpisodesWatchedState(head);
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




    }
}
